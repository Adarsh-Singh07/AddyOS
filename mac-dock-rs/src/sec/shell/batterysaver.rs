//! BatterySaver.cs: the "turn on at" level of the active power plan (public power API, no helper process). 100% engages
//! the saver whenever the PC runs on battery; the earlier level is restored to switch it off.
use windows::core::GUID;
use windows::Win32::Foundation::{LocalFree, HLOCAL};
use windows::Win32::System::Power::*;

const SUB: GUID = GUID::from_u128(0xde830923_a562_41af_a086_e3a2c6bad2da);
const THRESHOLD: GUID = GUID::from_u128(0xe69653ca_cf7f_4f05_aa73_cb833fa90ad4);

unsafe fn scheme() -> Option<GUID> {
    let mut p: *mut GUID = std::ptr::null_mut();
    if PowerGetActiveScheme(None, &mut p).0 != 0 || p.is_null() {
        return None;
    }
    let g = *p;
    let _ = LocalFree(Some(HLOCAL(p as *mut _)));
    Some(g)
}

fn level() -> Option<u32> {
    unsafe {
        let s = scheme()?;
        let mut v = 0u32;
        (PowerReadDCValueIndex(None, Some(&s), Some(&SUB), Some(&THRESHOLD), &mut v) == 0).then_some(v)
    }
}

fn write(v: u32) -> bool {
    unsafe {
        let Some(s) = scheme() else { return false };
        PowerWriteDCValueIndex(None, &s, Some(&SUB), Some(&THRESHOLD), v) == 0 && PowerSetActiveScheme(None, Some(&s)).0 == 0
    }
}

fn live() -> bool {
    unsafe {
        let mut ps = SYSTEM_POWER_STATUS::default();
        GetSystemPowerStatus(&mut ps).is_ok() && ps.SystemStatusFlag == 1
    }
}

/// Running now, or set to run as soon as the PC is unplugged.
pub fn is_on() -> bool {
    live() || level().map(|l| l >= 100).unwrap_or(false)
}

/// Switch off the UI thread; `saved` keeps the earlier level. Opens Windows Settings when Windows will not do it.
pub fn set_async(on: bool) {
    let a = crate::app();
    let mut back: u32 = a.cfg.os("saver-level", "20").parse().unwrap_or(20);
    if let Some(l) = level() {
        if on && l < 100 {
            a.cfg.set_option("saver-level", &l.to_string());
            a.cfg.reload();
        }
    }
    if back >= 100 {
        back = 20;
    }
    std::thread::spawn(move || {
        if level().is_some() && write(if on { 100 } else { back }) {
            if on {
                return;
            }
            std::thread::sleep(std::time::Duration::from_millis(1500));
            if !live() {
                return; // still running means it was switched on by hand, which only Windows can undo
            }
        }
        crate::sys::shell_open("ms-settings:batterysaver");
    });
}
