//! Animation clock: one thread paced by DwmFlush (the compositor's real vsync, so it follows the monitor's
//! native refresh rate, 60/120/144/240 Hz alike) posts WM_FRAME to the UI thread only while something animates.
//! Idle = thread parked on a condvar = 0% CPU. Springs use measured dt, so any refresh rate looks right.
use std::sync::atomic::{AtomicBool, AtomicU32, AtomicIsize, Ordering};
use std::sync::{Condvar, Mutex};
use windows::Win32::Foundation::*;
use windows::Win32::Graphics::Dwm::DwmFlush;
use windows::Win32::UI::WindowsAndMessaging::*;

pub const WM_FRAME: u32 = WM_APP + 7;
static ACTIVE: AtomicU32 = AtomicU32::new(0);
static PENDING: AtomicBool = AtomicBool::new(false);
static MSG: AtomicIsize = AtomicIsize::new(0);
static CV: (Mutex<()>, Condvar) = (Mutex::new(()), Condvar::new());

pub const DOCK: u32 = 1;
pub const LP: u32 = 2;
pub const MC: u32 = 4;
pub const SPOT: u32 = 8;
pub const CC: u32 = 16;
pub const ISLAND: u32 = 32;
pub const FP: u32 = 64;
pub const GENIE: u32 = 128;
pub const FAN: u32 = 256;
pub const PANEL: u32 = 512;

pub fn bit(t: usize) -> u32 {
    use crate::*;
    match t {
        T_DOCK => DOCK,
        T_LP => LP,
        T_MC => MC,
        T_SPOT => SPOT,
        T_CC => CC,
        T_ISLAND => ISLAND,
        T_FP => FP,
        T_GENIE => GENIE,
        _ => 0,
    }
}
pub fn start(b: u32) {
    if ACTIVE.fetch_or(b, Ordering::SeqCst) == 0 {
        let _g = CV.0.lock();
        CV.1.notify_all();
    }
}
pub fn stop(b: u32) {
    ACTIVE.fetch_and(!b, Ordering::SeqCst);
}
pub fn active() -> u32 {
    ACTIVE.load(Ordering::SeqCst)
}
pub fn frame_handled() {
    PENDING.store(false, Ordering::SeqCst);
}

/// Native refresh rate (Hz) of the monitor under the dock; informational (pacing comes from DwmFlush).
pub fn refresh_hz() -> u32 {
    use windows::Win32::Graphics::Gdi::*;
    unsafe {
        let mut dm = DEVMODEW { dmSize: std::mem::size_of::<DEVMODEW>() as u16, ..Default::default() };
        if EnumDisplaySettingsW(windows::core::PCWSTR::null(), ENUM_CURRENT_SETTINGS, &mut dm).as_bool() && dm.dmDisplayFrequency > 1 {
            dm.dmDisplayFrequency
        } else {
            60
        }
    }
}

/// Smoothed refresh interval of the dock's monitor (seconds, f32 bits). C# VsyncDriver.Dt.
static DT: AtomicU32 = AtomicU32::new(0);
/// Window whose monitor paces frames (the dock); 0 = primary monitor.
static PACE_HWND: AtomicIsize = AtomicIsize::new(0);
static RECHECK: AtomicBool = AtomicBool::new(true);

pub fn dt() -> f32 {
    let v = f32::from_bits(DT.load(Ordering::Relaxed));
    if v > 0.0 { v } else { 1.0 / refresh_hz().max(30) as f32 }
}
fn set_dt(v: f32) {
    DT.store(v.to_bits(), Ordering::Relaxed);
}
/// Pace frames by this window's monitor (call again after the dock moves monitor).
pub fn pace_by(h: HWND) {
    PACE_HWND.store(h.0 as isize, Ordering::SeqCst);
    RECHECK.store(true, Ordering::SeqCst);
}

/// Physics dt for one animation step, as C# does (FrameClock.Next + VsyncDriver.Frame): a gap of about one refresh
/// becomes the steady refresh interval, so springs advance by identical steps every frame and do not jitter;
/// the first step after idling uses one refresh; a stall is clamped to 50 ms.
pub fn frame_dt(real: f32) -> f32 {
    let dt = dt();
    if real > 0.25 {
        return dt; // first frame after idling (FrameClock.Reset)
    }
    let real = real.clamp(0.001, 0.05);
    if real < dt * 1.6 { dt } else { real }
}

type OpenFromHdc = unsafe extern "system" fn(*mut OpenAdapter) -> i32;
type WaitVblank = unsafe extern "system" fn(*const WaitArgs) -> i32;
type CloseAdapterFn = unsafe extern "system" fn(*const u32) -> i32;
type WaitClock = unsafe extern "system" fn(u32, *const isize, u32) -> u32;
#[repr(C)]
struct OpenAdapter {
    hdc: isize,
    h_adapter: u32,
    luid: [u32; 2],
    src: u32,
}
#[repr(C)]
struct WaitArgs {
    h_adapter: u32,
    h_device: u32,
    src: u32,
}

struct Waiter {
    open: Option<OpenFromHdc>,
    wait: Option<WaitVblank>,
    close: Option<CloseAdapterFn>,
    clock: Option<WaitClock>,
    args: Option<WaitArgs>,
    vblank_bad: bool,
    off_rate: i32,
    dcomp_misses: i32,
    dcomp_retry_at: std::time::Instant,
}

unsafe fn proc_addr(dll: &str, name: &str) -> Option<unsafe extern "system" fn() -> isize> {
    use windows::Win32::System::LibraryLoader::*;
    let d = crate::util::wide(dll);
    let m = LoadLibraryW(crate::util::pw(&d)).ok()?;
    let n = std::ffi::CString::new(name).ok()?;
    GetProcAddress(m, windows::core::PCSTR(n.as_ptr() as *const u8))
}

impl Waiter {
    fn new() -> Waiter {
        unsafe {
            Waiter {
                open: proc_addr("gdi32.dll", "D3DKMTOpenAdapterFromHdc").map(|f| std::mem::transmute(f)),
                wait: proc_addr("gdi32.dll", "D3DKMTWaitForVerticalBlankEvent").map(|f| std::mem::transmute(f)),
                close: proc_addr("gdi32.dll", "D3DKMTCloseAdapter").map(|f| std::mem::transmute(f)),
                clock: proc_addr("dcomp.dll", "DCompositionWaitForCompositorClock").map(|f| std::mem::transmute(f)),
                args: None,
                vblank_bad: false,
                off_rate: 0,
                dcomp_misses: 0,
                dcomp_retry_at: std::time::Instant::now(),
            }
        }
    }
    /// (Re)open the output of the pacing window's monitor and take its refresh rate (C# CheckMonitor + OpenOutput).
    fn open_output(&mut self) {
        use windows::Win32::Graphics::Gdi::*;
        RECHECK.store(false, Ordering::SeqCst);
        unsafe {
            if let (Some(a), Some(c)) = (self.args.take(), self.close) {
                c(&a.h_adapter);
            }
            let h = HWND(PACE_HWND.load(Ordering::SeqCst) as *mut _);
            let mon = if h.0.is_null() { MonitorFromPoint(POINT::default(), MONITOR_DEFAULTTOPRIMARY) } else { MonitorFromWindow(h, MONITOR_DEFAULTTOPRIMARY) };
            let mut mi = MONITORINFOEXW::default();
            mi.monitorInfo.cbSize = std::mem::size_of::<MONITORINFOEXW>() as u32;
            if !GetMonitorInfoW(mon, &mut mi as *mut _ as *mut MONITORINFO).as_bool() {
                return;
            }
            let dev = windows::core::PCWSTR(mi.szDevice.as_ptr());
            let mut dm = DEVMODEW { dmSize: std::mem::size_of::<DEVMODEW>() as u16, ..Default::default() };
            if EnumDisplaySettingsW(dev, ENUM_CURRENT_SETTINGS, &mut dm).as_bool() && dm.dmDisplayFrequency > 1 {
                set_dt(1.0 / dm.dmDisplayFrequency as f32);
            }
            if self.vblank_bad || std::env::var_os("MACDOCK_NOVBLANK").is_some() {
                return;
            }
            let Some(open) = self.open else { return };
            let dc = CreateDCW(dev, dev, windows::core::PCWSTR::null(), None);
            if dc.is_invalid() {
                return;
            }
            let mut oa = OpenAdapter { hdc: dc.0 as isize, h_adapter: 0, luid: [0; 2], src: 0 };
            let r = open(&mut oa);
            let _ = DeleteDC(dc);
            if r == 0 {
                self.args = Some(WaitArgs { h_adapter: oa.h_adapter, h_device: 0, src: oa.src });
            }
        }
    }
    /// Block until the next vblank of the dock's monitor; else the compositor clock; else DwmFlush (C# WaitFrame).
    fn wait_frame(&mut self) -> bool {
        if RECHECK.load(Ordering::SeqCst) {
            self.open_output();
        }
        unsafe {
            if let (Some(a), Some(w)) = (&self.args, self.wait) {
                if w(a) == 0 {
                    return true;
                }
                self.args = None;
            }
            if let Some(c) = self.clock {
                if std::time::Instant::now() >= self.dcomp_retry_at {
                    if c(0, std::ptr::null(), 25) == 0 {
                        self.dcomp_misses = 0;
                        return false;
                    }
                    self.dcomp_misses += 1;
                    if self.dcomp_misses >= 4 {
                        self.dcomp_misses = 0;
                        self.dcomp_retry_at = std::time::Instant::now() + std::time::Duration::from_secs(10);
                    } else {
                        return false;
                    }
                }
            }
            if DwmFlush().is_err() {
                std::thread::sleep(std::time::Duration::from_millis(4));
            }
        }
        false
    }
}

pub fn spawn(msg: isize) {
    MSG.store(msg, Ordering::SeqCst);
    std::thread::spawn(|| {
        unsafe {
            let _ = windows::Win32::Media::timeBeginPeriod(1);
            let _ = windows::Win32::System::Threading::SetThreadPriority(windows::Win32::System::Threading::GetCurrentThread(), windows::Win32::System::Threading::THREAD_PRIORITY_ABOVE_NORMAL);
        }
        let mut w = Waiter::new();
        loop {
            {
                let g = CV.0.lock().unwrap();
                let _ = CV.1.wait_timeout_while(g, std::time::Duration::from_secs(3600), |_| ACTIVE.load(Ordering::SeqCst) == 0);
            }
            RECHECK.store(true, Ordering::SeqCst); // the monitor or its rate may have changed while idle
            let mut prev: Option<std::time::Instant> = None;
            while ACTIVE.load(Ordering::SeqCst) != 0 {
                let vblank = w.wait_frame();
                let t = std::time::Instant::now();
                if let Some(p) = prev {
                    let d = t.duration_since(p).as_secs_f32();
                    let dt = dt();
                    if !vblank {
                        if d > 1.0 / 300.0 && d < 1.0 / 30.0 {
                            set_dt(dt * 0.85 + d * 0.15);
                        }
                    } else if d < dt * 0.5 || d > dt * 1.7 {
                        // the vblank wait is ticking off the monitor's rate: give up on it
                        w.off_rate += 1;
                        if w.off_rate > 12 {
                            w.vblank_bad = true;
                            w.off_rate = 0;
                            RECHECK.store(true, Ordering::SeqCst);
                        }
                    } else if w.off_rate > 0 {
                        w.off_rate -= 1;
                    }
                }
                prev = Some(t);
                // one step queued at a time: a slow step must not flood the UI thread's queue
                if !PENDING.swap(true, Ordering::SeqCst) {
                    unsafe {
                        let _ = PostMessageW(Some(HWND(MSG.load(Ordering::SeqCst) as *mut _)), WM_FRAME, WPARAM(0), LPARAM(0));
                    }
                }
            }
        }
    });
}
