//! Microphone / camera in use (C# PrivacyLive.cs + PrivacyScan in IslandPrivacy.cs), all read-only:
//! - the CapabilityAccessManager consent store (registry), which newer Windows builds no longer keep current,
//! - active Core Audio capture sessions (microphone, with the process id),
//! - Media Foundation's sensor activity monitor (camera, with the process ids streaming).
//! A worker refreshes `uses()` every 1.5 s; nothing runs on the UI thread.
use std::collections::HashMap;
use std::sync::Mutex;
use windows::core::implement;
use windows::Win32::Media::Audio::*;
use windows::Win32::Media::MediaFoundation::*;
use windows::Win32::System::Com::*;

#[derive(Clone, PartialEq, Debug)]
pub struct Use {
    pub kind: u8, // 0 microphone, 1 camera, 2 screen capture
    pub app: String,
}

static USES: Mutex<Vec<Use>> = Mutex::new(Vec::new());
static CAMERAS: Mutex<Option<HashMap<String, Vec<u32>>>> = Mutex::new(None);
pub static VERSION: std::sync::atomic::AtomicU32 = std::sync::atomic::AtomicU32::new(0);

/// Current uses (microphone first), newest scan.
pub fn uses() -> Vec<Use> {
    USES.lock().map(|u| u.clone()).unwrap_or_default()
}
pub fn mic_cam() -> (bool, bool) {
    let u = uses();
    (u.iter().any(|x| x.kind == 0), u.iter().any(|x| x.kind == 1))
}

pub fn start() {
    static STARTED: std::sync::atomic::AtomicBool = std::sync::atomic::AtomicBool::new(false);
    if STARTED.swap(true, std::sync::atomic::Ordering::SeqCst) {
        return;
    }
    std::thread::spawn(|| {
        unsafe {
            let _ = CoInitializeEx(None, COINIT_MULTITHREADED);
        }
        let _monitor = start_camera_monitor();
        loop {
            let mut list = scan();
            list.sort_by_key(|u| u.kind);
            let changed = USES.lock().map(|mut u| if *u != list { *u = list; true } else { false }).unwrap_or(false);
            if changed {
                VERSION.fetch_add(1, std::sync::atomic::Ordering::SeqCst);
            }
            std::thread::sleep(std::time::Duration::from_millis(1500));
        }
    });
}

fn add(list: &mut Vec<Use>, kind: u8, app: String) {
    if !app.is_empty() && !list.iter().any(|u| u.kind == kind && u.app == app) {
        list.push(Use { kind, app });
    }
}

fn scan() -> Vec<Use> {
    let mut list = vec![];
    for (i, cap) in ["microphone", "webcam", "graphicsCaptureProgrammatic", "graphicsCaptureWithoutBorder"].iter().enumerate() {
        for app in consent_in_use(cap) {
            add(&mut list, (i as u8).min(2), app);
        }
    }
    for pid in capture_session_pids() {
        if let Some(exe) = Some(crate::sys::exe_of_pid(pid)).filter(|e| !e.is_empty()) {
            add(&mut list, 0, exe_name(&exe));
        }
    }
    let streaming: Vec<u32> = CAMERAS.lock().ok().and_then(|c| c.as_ref().map(|m| m.values().flatten().copied().collect())).unwrap_or_default();
    for pid in streaming {
        if let Some(exe) = Some(crate::sys::exe_of_pid(pid)).filter(|e| !e.is_empty()) {
            add(&mut list, 1, exe_name(&exe));
        }
    }
    list
}

fn exe_name(exe: &str) -> String {
    let base = exe.rsplit(['\\', '/']).next().unwrap_or(exe);
    let stem = base.strip_suffix(".exe").or_else(|| base.strip_suffix(".EXE")).unwrap_or(base);
    crate::dock::nice_name(stem)
}

/// Package family name -> readable app name ("Microsoft.WindowsCamera_8wekyb3d8bbwe" -> "Windows Camera").
fn package_name(n: &str) -> String {
    let core = n.split('_').next().unwrap_or(n);
    let last = core.rsplit('.').next().unwrap_or(core);
    let mut out = String::new();
    for (i, c) in last.chars().enumerate() {
        if i > 0 && c.is_uppercase() && !out.ends_with(' ') {
            out.push(' ');
        }
        out.push(c);
    }
    out
}

fn running(exe: &str) -> bool {
    let name = exe.rsplit(['\\', '/']).next().unwrap_or(exe).to_lowercase();
    process_names().iter().any(|p| *p == name)
}

fn consent_in_use(cap: &str) -> Vec<String> {
    use crate::util::*;
    use windows::Win32::Foundation::*;
    use windows::Win32::System::Registry::*;
    fn busy(k: HKEY) -> bool {
        unsafe {
            let (mut a, mut b) = (0u64, 0u64);
            let mut sz = 8u32;
            let na = wide("LastUsedTimeStart");
            let nb = wide("LastUsedTimeStop");
            let ra = RegQueryValueExW(k, pw(&na), None, None, Some(&mut a as *mut _ as *mut u8), Some(&mut sz));
            sz = 8;
            let rb = RegQueryValueExW(k, pw(&nb), None, None, Some(&mut b as *mut _ as *mut u8), Some(&mut sz));
            ra.is_ok() && rb.is_ok() && a > 0 && b == 0
        }
    }
    fn subkeys(k: HKEY) -> Vec<String> {
        let mut v = vec![];
        unsafe {
            for i in 0.. {
                let mut buf = [0u16; 512];
                let mut n = buf.len() as u32;
                if RegEnumKeyExW(k, i, Some(windows::core::PWSTR(buf.as_mut_ptr())), &mut n, None, None, None, None) != ERROR_SUCCESS {
                    break;
                }
                v.push(String::from_utf16_lossy(&buf[..n as usize]));
            }
        }
        v
    }
    fn open(root: HKEY, path: &str) -> Option<HKEY> {
        unsafe {
            let mut h = HKEY::default();
            let p = wide(path);
            RegOpenKeyExW(root, pw(&p), None, KEY_READ, &mut h).is_ok().then_some(h)
        }
    }
    let mut out = vec![];
    let base = format!("Software\\Microsoft\\Windows\\CurrentVersion\\CapabilityAccessManager\\ConsentStore\\{}", cap);
    let Some(k) = open(HKEY_CURRENT_USER, &base) else { return out };
    for n in subkeys(k) {
        let Some(s) = open(k, &n) else { continue };
        if n != "NonPackaged" {
            if busy(s) {
                out.push(package_name(&n));
            }
        } else {
            for m in subkeys(s) {
                if let Some(t) = open(s, &m) {
                    let exe = m.replace('#', "\\");
                    // a crashed app can leave its entry "in use": list it only while it runs
                    if busy(t) && running(&exe) {
                        out.push(exe_name(&exe));
                    }
                    unsafe {
                        let _ = RegCloseKey(t);
                    }
                }
            }
        }
        unsafe {
            let _ = RegCloseKey(s);
        }
    }
    unsafe {
        let _ = RegCloseKey(k);
    }
    out
}

/// Process ids with an active capture (microphone) audio session.
fn capture_session_pids() -> Vec<u32> {
    let mut pids = vec![];
    unsafe {
        let Ok(en) = CoCreateInstance::<_, IMMDeviceEnumerator>(&MMDeviceEnumerator, None, CLSCTX_ALL) else { return pids };
        let Ok(devs) = en.EnumAudioEndpoints(eCapture, DEVICE_STATE_ACTIVE) else { return pids };
        let n = devs.GetCount().unwrap_or(0);
        for d in 0..n {
            let Ok(dev) = devs.Item(d) else { continue };
            let Ok(mgr) = dev.Activate::<IAudioSessionManager2>(CLSCTX_ALL, None) else { continue };
            let Ok(list) = mgr.GetSessionEnumerator() else { continue };
            let m = list.GetCount().unwrap_or(0);
            for i in 0..m {
                let Ok(s) = list.GetSession(i) else { continue };
                if s.GetState().map(|st| st == AudioSessionStateActive).unwrap_or(false) {
                    if let Ok(s2) = windows::core::Interface::cast::<IAudioSessionControl2>(&s) {
                        if let Ok(pid) = s2.GetProcessId() {
                            if pid != 0 && !pids.contains(&pid) {
                                pids.push(pid);
                            }
                        }
                    }
                }
            }
        }
    }
    pids
}

#[implement(IMFSensorActivitiesReportCallback)]
struct CameraCallback;

impl IMFSensorActivitiesReportCallback_Impl for CameraCallback_Impl {
    fn OnActivitiesReport(&self, reports: windows::core::Ref<IMFSensorActivitiesReport>) -> windows::core::Result<()> {
        let Some(reports) = reports.as_ref() else { return Ok(()) };
        unsafe {
            let n = reports.GetCount().unwrap_or(0);
            for i in 0..n {
                let Ok(r) = reports.GetActivityReport(i) else { continue };
                let mut link = vec![0u16; 1024];
                let mut written = 0u32;
                let _ = r.GetSymbolicLink(&mut link, &mut written);
                let link = String::from_utf16_lossy(&link[..(written as usize).min(1024)]).trim_end_matches('\0').to_string();
                let mut pids = vec![];
                for k in 0..r.GetProcessCount().unwrap_or(0) {
                    let Ok(a) = r.GetProcessActivity(k) else { continue };
                    if a.GetStreamingState().map(|b| b.as_bool()).unwrap_or(false) {
                        if let Ok(pid) = a.GetProcessId() {
                            pids.push(pid);
                        }
                    }
                }
                if let Ok(mut c) = CAMERAS.lock() {
                    c.get_or_insert_with(HashMap::new).insert(link, pids);
                }
            }
        }
        Ok(())
    }
}

/// Held for the life of the worker; None on Windows builds without the sensor monitor (consent store still works).
fn start_camera_monitor() -> Option<IMFSensorActivityMonitor> {
    unsafe {
        MFStartup(MF_VERSION, MFSTARTUP_LITE).ok()?;
        let cb: IMFSensorActivitiesReportCallback = CameraCallback.into();
        let m = MFCreateSensorActivityMonitor(&cb).ok()?;
        m.Start().ok()?;
        Some(m)
    }
}

/// Lower-case exe names of running processes (Toolhelp snapshot).
fn process_names() -> Vec<String> {
    use windows::Win32::Foundation::CloseHandle;
    use windows::Win32::System::Diagnostics::ToolHelp::*;
    let mut v = vec![];
    unsafe {
        let Ok(snap) = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0) else { return v };
        let mut e = PROCESSENTRY32W { dwSize: std::mem::size_of::<PROCESSENTRY32W>() as u32, ..Default::default() };
        if Process32FirstW(snap, &mut e).is_ok() {
            loop {
                let n = e.szExeFile.iter().position(|&c| c == 0).unwrap_or(e.szExeFile.len());
                v.push(String::from_utf16_lossy(&e.szExeFile[..n]).to_lowercase());
                if Process32NextW(snap, &mut e).is_err() {
                    break;
                }
            }
        }
        let _ = CloseHandle(snap);
    }
    v
}
