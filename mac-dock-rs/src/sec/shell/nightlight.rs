//! SettingHandler.cs + ControlCenter.cs NightLight: the switch goes through Windows' own Settings handler
//! (SettingsHandlers_Display.dll, in-process, no window). The interface is undocumented, so it is called by vtable slot.
use std::ffi::c_void;
use std::sync::Mutex;
use windows::core::{s, w, IInspectable, Interface, HRESULT, HSTRING};
use windows::Foundation::PropertyValue;
use windows::Win32::System::LibraryLoader::{GetProcAddress, LoadLibraryW};
use windows::Win32::System::Registry::*;

// vtable slots (IInspectable ends at 5)
const IS_ENABLED: usize = 9;
const SET_VALUE: usize = 14;

static GATE: Mutex<()> = Mutex::new(());

fn raw(s: &HSTRING) -> *mut c_void {
    // HSTRING is a transparent handle
    unsafe { std::mem::transmute_copy(s) }
}

unsafe fn slot(obj: *mut c_void, n: usize) -> *const c_void {
    *(*(obj as *const *const *const c_void)).add(n)
}

/// Calls the handler for `id` with a boolean value. The handler object is released afterwards.
unsafe fn put_bool(id: &str, on: bool) -> Result<(), String> {
    let _ = windows::Win32::System::Com::CoInitializeEx(None, windows::Win32::System::Com::COINIT_MULTITHREADED);
    let module = LoadLibraryW(w!("SettingsHandlers_Display.dll")).map_err(|e| e.message())?;
    let get = GetProcAddress(module, s!("GetSetting")).ok_or("Night light handler not found")?;
    let get: extern "system" fn(*mut c_void, *mut *mut c_void, isize) -> HRESULT = std::mem::transmute(get);
    let name = HSTRING::from(id);
    let mut item: *mut c_void = std::ptr::null_mut();
    get(raw(&name), &mut item, 0).ok().map_err(|e| e.message())?;
    if item.is_null() {
        return Err("Night light setting not available".into());
    }
    let owner = windows::core::IUnknown::from_raw(item); // releases on drop
    // a new handler loads in the background and reports a placeholder until it is enabled
    let enabled: extern "system" fn(*mut c_void, *mut u8) -> HRESULT = std::mem::transmute(slot(item, IS_ENABLED));
    let mut ok = 0u8;
    for _ in 0..100 {
        std::thread::sleep(std::time::Duration::from_millis(10));
        enabled(item, &mut ok).ok().map_err(|e| e.message())?;
        if ok != 0 {
            break;
        }
    }
    std::thread::sleep(std::time::Duration::from_millis(50));
    let value: IInspectable = PropertyValue::CreateBoolean(on).map_err(|e| e.message())?;
    let key = HSTRING::from("Value");
    let set: extern "system" fn(*mut c_void, *mut c_void, *mut c_void) -> HRESULT = std::mem::transmute(slot(item, SET_VALUE));
    let r = set(item, raw(&key), value.as_raw()).ok().map_err(|e| e.message());
    // the stored switch follows a moment later; keep the handler alive until it has
    for _ in 0..60 {
        if is_on() == Some(on) {
            break;
        }
        std::thread::sleep(std::time::Duration::from_millis(50));
    }
    drop(owner);
    r
}

/// Current state from the CloudStore blob; None when it is not recognised.
pub fn is_on() -> Option<bool> {
    let key = crate::util::wide("Software\\Microsoft\\Windows\\CurrentVersion\\CloudStore\\Store\\DefaultAccount\\Current\\default$windows.data.bluelightreduction.bluelightreductionstate\\windows.data.bluelightreduction.bluelightreductionstate");
    let name = crate::util::wide("Data");
    let mut buf = [0u8; 1024];
    let mut size = buf.len() as u32;
    unsafe {
        if RegGetValueW(HKEY_CURRENT_USER, crate::util::pw(&key), crate::util::pw(&name), RRF_RT_REG_BINARY, None, Some(buf.as_mut_ptr() as *mut c_void), Some(&mut size)).is_err() {
            return None;
        }
    }
    if size < 41 {
        return None;
    }
    match buf[18] {
        0x15 if size >= 43 => Some(true),
        0x13 => Some(false),
        _ => None,
    }
}

/// Switch Night light off the UI thread; opens Windows Settings if Windows refuses.
pub fn set_async(on: bool) {
    std::thread::spawn(move || {
        let _g = GATE.lock();
        if let Err(e) = unsafe { put_bool("SystemSettings_Display_BlueLight_ManualToggleQuickAction", on) } {
            crate::util::log(&format!("night light: {}", e));
            crate::sys::shell_open("ms-settings:nightlight");
        }
    });
}
