//! Core Audio for Now Playing: output peak meter, system volume, the output list and default switch, and the
//! per-app sessions (C# OutputMeter, Audio.Outputs/SetDefault/Volume, AppVolume).
#![allow(non_snake_case)]
use std::cell::RefCell;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::Mutex;
use std::time::Instant;
use windows::Win32::Devices::FunctionDiscovery::PKEY_Device_FriendlyName;
use windows::Win32::Media::Audio::Endpoints::{IAudioEndpointVolume, IAudioMeterInformation};
use windows::Win32::Media::Audio::*;
use windows::Win32::System::Com::*;
use windows::Win32::System::Threading::*;
use windows_core::{Interface, GUID, HRESULT, PCWSTR, PWSTR};

// Undocumented, but the only way to switch the default device (the same call the Sound control panel makes).
#[windows_core::interface("f8679f50-850a-41cf-9c72-430f290290c8")]
unsafe trait IPolicyConfig: windows_core::IUnknown {
    fn GetMixFormat(&self) -> HRESULT;
    fn GetDeviceFormat(&self) -> HRESULT;
    fn ResetDeviceFormat(&self) -> HRESULT;
    fn SetDeviceFormat(&self) -> HRESULT;
    fn GetProcessingPeriod(&self) -> HRESULT;
    fn SetProcessingPeriod(&self) -> HRESULT;
    fn GetShareMode(&self) -> HRESULT;
    fn SetShareMode(&self) -> HRESULT;
    fn GetPropertyValue(&self) -> HRESULT;
    fn SetPropertyValue(&self) -> HRESULT;
    fn SetDefaultEndpoint(&self, id: PCWSTR, role: i32) -> HRESULT;
}
const POLICY_CONFIG: GUID = GUID::from_u128(0x870af99c_171d_4f9e_af0d_e63df40c2bc9);

unsafe fn default_device() -> Option<IMMDevice> {
    let en: IMMDeviceEnumerator = CoCreateInstance(&MMDeviceEnumerator, None, CLSCTX_ALL).ok()?;
    en.GetDefaultAudioEndpoint(eRender, eMultimedia).ok()
}

struct Cached<T> {
    value: Option<T>,
    at: Option<Instant>,
}
impl<T: Clone> Cached<T> {
    fn get(&mut self, secs: f32, make: impl FnOnce() -> Option<T>) -> Option<T> {
        let age = self.at.map(|t| t.elapsed().as_secs_f32()).unwrap_or(f32::MAX);
        if age > secs || (self.value.is_none() && age > 2.0) {
            self.at = Some(Instant::now());
            self.value = make();
        }
        self.value.clone()
    }
}

thread_local! {
    static METER: RefCell<Cached<IAudioMeterInformation>> = RefCell::new(Cached { value: None, at: None });
    static VOLUME: RefCell<Cached<IAudioEndpointVolume>> = RefCell::new(Cached { value: None, at: None });
}

/// Peak level of the default output, 0..1; -1 without a meter. UI thread (COM already initialised).
pub fn peak() -> f32 {
    METER.with(|m| {
        let meter = m.borrow_mut().get(5.0, || unsafe { default_device()?.Activate::<IAudioMeterInformation>(CLSCTX_ALL, None).ok() });
        match meter.and_then(|x| unsafe { x.GetPeakValue().ok() }) {
            Some(p) => p,
            None => {
                m.borrow_mut().value = None;
                -1.0
            }
        }
    })
}

fn endpoint() -> Option<IAudioEndpointVolume> {
    VOLUME.with(|v| v.borrow_mut().get(1.0, || unsafe { default_device()?.Activate::<IAudioEndpointVolume>(CLSCTX_ALL, None).ok() }))
}
/// 0..1, or None if there is no output device.
pub fn volume() -> Option<f32> {
    unsafe { endpoint()?.GetMasterVolumeLevelScalar().ok() }
}
pub fn set_volume(v: f32) {
    if let Some(e) = endpoint() {
        unsafe {
            let _ = e.SetMasterVolumeLevelScalar(v.clamp(0.0, 1.0), std::ptr::null());
        }
    }
}

#[derive(Clone, Default)]
pub struct Outputs {
    pub all: Vec<(String, String)>, // (id, name)
    pub default: String,
}

static OUTPUTS: Mutex<Option<Outputs>> = Mutex::new(None);
static READ_AT: Mutex<Option<Instant>> = Mutex::new(None);
static READING: AtomicBool = AtomicBool::new(false);

pub fn outputs() -> Option<Outputs> {
    OUTPUTS.lock().ok().and_then(|o| o.clone())
}

/// Re-reads the active outputs in the background (at most every 3 s unless `now`).
pub fn refresh_outputs(now: bool) {
    let fresh = READ_AT.lock().ok().and_then(|t| *t).map(|t| t.elapsed().as_secs_f32() < 3.0).unwrap_or(false);
    if (!now && fresh && outputs().is_some()) || READING.swap(true, Ordering::SeqCst) {
        return;
    }
    std::thread::spawn(|| {
        let list = unsafe {
            let _ = CoInitializeEx(None, COINIT_MULTITHREADED);
            let l = read_outputs();
            CoUninitialize();
            l
        };
        if let Ok(mut o) = OUTPUTS.lock() {
            *o = Some(list);
        }
        if let Ok(mut t) = READ_AT.lock() {
            *t = Some(Instant::now());
        }
        READING.store(false, Ordering::SeqCst);
    });
}

unsafe fn take(p: PWSTR) -> String {
    let s = p.to_string().unwrap_or_default();
    CoTaskMemFree(Some(p.0 as *const _));
    s
}

unsafe fn read_outputs() -> Outputs {
    let mut out = Outputs::default();
    let Ok(en) = CoCreateInstance::<_, IMMDeviceEnumerator>(&MMDeviceEnumerator, None, CLSCTX_ALL) else { return out };
    if let Ok(id) = en.GetDefaultAudioEndpoint(eRender, eMultimedia).and_then(|d| d.GetId()) {
        out.default = take(id);
    }
    let Ok(all) = en.EnumAudioEndpoints(eRender, DEVICE_STATE_ACTIVE) else { return out };
    for i in 0..all.GetCount().unwrap_or(0) {
        let Ok(dev) = all.Item(i) else { continue };
        let Ok(id) = dev.GetId() else { continue };
        let name = dev
            .OpenPropertyStore(STGM_READ)
            .and_then(|s| s.GetValue(&PKEY_Device_FriendlyName))
            .map(|v| v.to_string())
            .ok()
            .filter(|n| !n.is_empty())
            .unwrap_or_else(|| "Output device".into());
        out.all.push((take(id), name));
    }
    out
}

pub fn choose_output(id: &str) {
    if let Ok(mut o) = OUTPUTS.lock() {
        if let Some(o) = o.as_mut() {
            o.default = id.to_string();
        }
    }
    if let Ok(mut t) = READ_AT.lock() {
        *t = Some(Instant::now());
    }
    VOLUME.with(|v| v.borrow_mut().at = None);
    METER.with(|m| m.borrow_mut().at = None);
    let id = crate::util::wide(id);
    std::thread::spawn(move || unsafe {
        let _ = CoInitializeEx(None, COINIT_MULTITHREADED);
        if let Ok(p) = CoCreateInstance::<_, IPolicyConfig>(&POLICY_CONFIG, None, CLSCTX_ALL) {
            for role in 0..3 {
                let _ = p.SetDefaultEndpoint(crate::util::pw(&id), role);
            }
        }
        CoUninitialize();
    });
}

/// One app's session on the default output (what Volume Mixer shows).
pub struct AppSession {
    pub name: String,
    vol: ISimpleAudioVolume,
}
impl AppSession {
    pub fn level(&self) -> f32 {
        unsafe { self.vol.GetMasterVolume().unwrap_or(0.0) }
    }
    pub fn set(&self, v: f32) {
        unsafe {
            let _ = self.vol.SetMasterVolume(v.clamp(0.0, 1.0), std::ptr::null());
        }
    }
}

pub fn app_sessions() -> Vec<AppSession> {
    let mut res: Vec<AppSession> = vec![];
    unsafe {
        let Some(dev) = default_device() else { return res };
        let Ok(mgr) = dev.Activate::<IAudioSessionManager2>(CLSCTX_ALL, None) else { return res };
        let Ok(list) = mgr.GetSessionEnumerator() else { return res };
        for i in 0..list.GetCount().unwrap_or(0) {
            let Ok(c) = list.GetSession(i).and_then(|c| c.cast::<IAudioSessionControl2>()) else { continue };
            let pid = c.GetProcessId().unwrap_or(0);
            if pid == 0 || c.IsSystemSoundsSession().0 == 0 {
                continue;
            }
            let Some(name) = process_name(pid) else { continue };
            if res.iter().any(|s| s.name == name) {
                continue;
            }
            if let Ok(vol) = c.cast::<ISimpleAudioVolume>() {
                res.push(AppSession { name, vol });
            }
        }
    }
    res
}

unsafe fn process_name(pid: u32) -> Option<String> {
    let h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid).ok()?;
    let mut buf = [0u16; 520];
    let mut n = buf.len() as u32;
    let r = QueryFullProcessImageNameW(h, PROCESS_NAME_WIN32, PWSTR(buf.as_mut_ptr()), &mut n);
    let _ = windows::Win32::Foundation::CloseHandle(h);
    r.ok()?;
    let path = String::from_utf16_lossy(&buf[..n as usize]);
    std::path::Path::new(&path).file_stem().map(|s| s.to_string_lossy().into_owned())
}
