//! C# Pwa.cs: Chromium web apps ("Install as app" in Brave, Edge or Chrome). Each has its own AppUserModelID, which its
//! windows carry, so a running web app is told apart from the browser. Also their own icon from the Start-menu shortcut.
use crate::gfx::Pixels;
use crate::sys::{hw, window_aumid};
use crate::util::*;
use std::collections::HashMap;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, LazyLock, Mutex};
use std::time::Instant;
use windows::core::{Interface, BOOL, PCWSTR};
use windows::Win32::Foundation::*;
use windows::Win32::System::Com::*;
use windows::Win32::System::Registry::*;
use windows::Win32::UI::Shell::*;
use windows::Win32::UI::WindowsAndMessaging::*;

pub const APPS_FOLDER: &str = "shell:AppsFolder\\";

static SPLIT: AtomicBool = AtomicBool::new(true);
/// Settings > Dock "Web apps get their own Dock icons".
pub fn set_split(v: bool) {
    SPLIT.store(v, Ordering::Relaxed);
}

fn starts_ci(s: &str, p: &str) -> bool {
    s.len() >= p.len() && s.as_bytes()[..p.len()].eq_ignore_ascii_case(p.as_bytes())
}

/// True for the AppsFolder id of a Chromium web app.
pub fn is_web_app_id(id: &str) -> bool {
    let low = id.to_ascii_lowercase();
    if low.find("._crx_").map(|i| i > 0).unwrap_or(false) {
        return true;
    }
    // "<Browser>._<app name>" or "<Browser>.<host>_<path>"; the browser's own window id is just "<Browser>"
    if id.contains('!') || id.contains('\\') {
        return false;
    }
    let Some(dot) = id.find('.') else { return false };
    if dot == 0 || dot >= id.len() - 1 {
        return false;
    }
    if low.starts_with("microsoft.edge.") {
        return true;
    }
    let b = &low[..dot];
    ["brave", "chrome", "msedge", "chromium", "vivaldi", "opera"].iter().any(|p| b.starts_with(p)) || b == "safari"
}

/// A window id that should get its own Dock tile (the switch applies here).
pub fn is_web_window(aumid: &str) -> bool {
    SPLIT.load(Ordering::Relaxed) && is_web_app_id(aumid)
}

/// The same web app: equal ids, or one is the other plus a ".<profile>" style suffix.
pub fn same_app(a: &str, b: &str) -> bool {
    if a.is_empty() || b.is_empty() {
        return false;
    }
    a.eq_ignore_ascii_case(b) || starts_ci(a, &format!("{}.", b)) || starts_ci(b, &format!("{}.", a))
}

/// The id inside "shell:AppsFolder\<id>", or None for any other target.
pub fn id_of_target(target: &str) -> Option<&str> {
    if starts_ci(target, APPS_FOLDER) { Some(&target[APPS_FOLDER.len()..]) } else { None }
}

/// The icon the window itself carries (Chromium sets the web app's icon on its window).
pub fn window_icon(hwnd: isize) -> Option<Pixels> {
    unsafe {
        let mut h = 0usize;
        for which in [ICON_BIG as usize, ICON_SMALL as usize] {
            SendMessageTimeoutW(hw(hwnd), WM_GETICON, WPARAM(which), LPARAM(0), SMTO_ABORTIFHUNG, 200, Some(&mut h));
            if h != 0 {
                break;
            }
        }
        if h == 0 {
            h = GetClassLongPtrW(hw(hwnd), GCLP_HICON);
        }
        if h == 0 {
            return None;
        }
        crate::icons::from_hicon(HICON(h as *mut _))
    }
}

struct Find {
    id: String,
    any: bool,
    found: isize,
}
unsafe extern "system" fn find_cb(h: HWND, lp: LPARAM) -> BOOL {
    let f = &mut *(lp.0 as *mut Find);
    if !IsWindowVisible(h).as_bool() || GetWindowTextLengthW(h) == 0 || IsHungAppWindow(h).as_bool() {
        return true.into();
    }
    let mut cls = [0u16; 64];
    let n = GetClassNameW(h, &mut cls);
    if !f.any && String::from_utf16_lossy(&cls[..n.max(0) as usize]) != "Chrome_WidgetWin_1" {
        return true.into();
    }
    if !same_app(&window_aumid(h.0 as isize), &f.id) {
        return true.into();
    }
    f.found = h.0 as isize;
    false.into()
}
/// The visible window of the app with this AppUserModelID. `any` = not only Chromium windows.
pub fn find_window(aumid: &str, any: bool) -> Option<isize> {
    let mut f = Find { id: aumid.to_string(), any, found: 0 };
    unsafe {
        let _ = EnumWindows(Some(find_cb), LPARAM(&mut f as *mut _ as isize));
    }
    if f.found != 0 { Some(f.found) } else { None }
}

/// An AppsFolder web app that is already open is brought forward instead of opening a second window.
/// True = handled; false = the caller starts the target as usual.
pub fn raise_if_open(target: &str) -> bool {
    match id_of_target(target) {
        Some(id) if is_web_app_id(id) => match find_window(id, false) {
            Some(w) => {
                crate::sys::activate(w);
                true
            }
            None => false,
        },
        _ => false,
    }
}

/// Starts (or activates) the app with this id and hands it the argument string of a clicked toast.
pub fn activate_with_arguments(aumid: &str, arguments: &str) -> bool {
    unsafe {
        let Ok(m) = CoCreateInstance::<_, IApplicationActivationManager>(&ApplicationActivationManager, None, CLSCTX_INPROC_SERVER) else { return false };
        let (a, b) = (wide(aumid), wide(arguments));
        m.ActivateApplication(pw(&a), pw(&b), AO_NONE).is_ok()
    }
}

const BLOCKED_SCHEMES: [&str; 14] = ["file", "javascript", "vbscript", "data", "ms-msdt", "search-ms", "search", "ms-officecmd", "ms-appinstaller", "ms-cxh", "ms-cxh-full", "shell", "cmd", ""];

/// A link a notification may open: http(s), or a protocol some installed app has registered.
pub fn is_safe_link(link: &str) -> bool {
    let link = link.trim();
    if link.is_empty() || link.len() > 2048 || link.starts_with("\\\\") {
        return false;
    }
    let Some((scheme, _)) = link.split_once(':') else { return false };
    let scheme = scheme.to_ascii_lowercase();
    if scheme.len() < 2 || !scheme.starts_with(|c: char| c.is_ascii_alphabetic()) || !scheme.chars().all(|c| c.is_ascii_alphanumeric() || "+-.".contains(c)) || BLOCKED_SCHEMES.contains(&scheme.as_str()) {
        return false;
    }
    if scheme == "http" || scheme == "https" {
        return true;
    }
    unsafe {
        let k = wide(&scheme);
        let mut h = HKEY::default();
        if RegOpenKeyExW(HKEY_CLASSES_ROOT, pw(&k), None, KEY_READ, &mut h).is_err() {
            return false;
        }
        let n = wide("URL Protocol");
        let ok = RegQueryValueExW(h, pw(&n), None, None, None, None).is_ok();
        let _ = RegCloseKey(h);
        ok
    }
}

// ---------- Start-menu shortcuts (read on a worker, cached for a minute) ----------

struct Lnk {
    name: String, // normalized file stem
    args: String,
    icon: String,
}

static LINKS: LazyLock<Mutex<Option<(Instant, Arc<Vec<Lnk>>)>>> = LazyLock::new(Default::default);
static SCANNING: AtomicBool = AtomicBool::new(false);
/// target (lower case) -> dock label, recorded by the UI thread for the icon workers
static LABELS: LazyLock<Mutex<HashMap<String, String>>> = LazyLock::new(Default::default);
static PINNED_LNK: LazyLock<Mutex<HashMap<String, (Instant, bool)>>> = LazyLock::new(Default::default);

fn read_lnk(path: &str) -> Option<(String, String)> {
    unsafe {
        let link: IShellLinkW = CoCreateInstance(&ShellLink, None, CLSCTX_INPROC_SERVER).ok()?;
        let pf: IPersistFile = link.cast().ok()?;
        let wp = wide(path);
        pf.Load(PCWSTR(wp.as_ptr()), STGM_READ).ok()?;
        let mut args = [0u16; 2048];
        let _ = link.GetArguments(&mut args);
        let mut icon = [0u16; 1024];
        let mut idx = 0;
        let _ = link.GetIconLocation(&mut icon, &mut idx);
        Some((from_wide(&args), expand_env(&from_wide(&icon))))
    }
}

fn walk(dir: &Path, depth: u32, out: &mut Vec<PathBuf>) {
    let Ok(rd) = std::fs::read_dir(dir) else { return };
    for e in rd.flatten() {
        let p = e.path();
        if e.file_type().map(|t| t.is_dir()).unwrap_or(false) {
            if depth < 6 {
                walk(&p, depth + 1, out);
            }
        } else if p.extension().map(|x| x.eq_ignore_ascii_case("lnk")).unwrap_or(false) {
            out.push(p);
        }
    }
}

fn normalize(s: &str) -> String {
    s.chars().filter(|c| c.is_alphanumeric()).flat_map(|c| c.to_lowercase()).collect()
}

fn is_app_args(args: &str) -> bool {
    let l = args.to_ascii_lowercase();
    l.contains("--app-id") || l.contains("--app=")
}

/// Reads the Start menu on a background thread; tells the dock once, if it found web apps.
pub fn rescan() {
    if SCANNING.swap(true, Ordering::SeqCst) {
        return;
    }
    std::thread::spawn(|| {
        unsafe {
            let _ = CoInitializeEx(None, COINIT_APARTMENTTHREADED);
        }
        let mut files = vec![];
        for var in ["APPDATA", "ProgramData"] {
            if let Ok(b) = std::env::var(var) {
                walk(&Path::new(&b).join("Microsoft\\Windows\\Start Menu\\Programs"), 0, &mut files);
            }
        }
        let mut list = vec![];
        for f in files {
            let Some((args, icon)) = read_lnk(&f.to_string_lossy()) else { continue };
            if !is_app_args(&args) {
                continue; // only web app shortcuts matter
            }
            let name = normalize(&f.file_stem().map(|s| s.to_string_lossy().to_string()).unwrap_or_default());
            list.push(Lnk { name, args, icon });
        }
        let any = !list.is_empty();
        let first = {
            let mut l = LINKS.lock().unwrap();
            let first = l.is_none();
            *l = Some((Instant::now(), Arc::new(list)));
            first
        };
        SCANNING.store(false, Ordering::SeqCst);
        if first && any {
            super::post(super::MSG_ICONS, 0, 0);
        }
        unsafe {
            CoUninitialize();
        }
    });
}

fn links() -> Option<Arc<Vec<Lnk>>> {
    let (stale, v) = match LINKS.lock().unwrap().as_ref() {
        Some((t, v)) => (t.elapsed().as_secs() >= 60, Some(v.clone())),
        None => (true, None),
    };
    if stale {
        rescan();
    }
    v
}

fn app_url(args: &str) -> Option<String> {
    let i = args.to_ascii_lowercase().find("--app=")?;
    let url = args[i + 6..].trim_start_matches('"');
    Some(url.split(['"', ' ']).next().unwrap_or("").to_string())
}

fn is_shortcut(target: &str) -> bool {
    id_of_target(target).is_none() && target.to_ascii_lowercase().ends_with(".lnk")
}

/// The matching web app shortcut: (its .ico if any, the "--app=" address if it has none).
fn shortcut_icon(name: &str, host: Option<&str>) -> (Option<String>, Option<String>) {
    let Some(list) = links() else { return (None, None) };
    let wanted = normalize(name);
    let mut url = None;
    for l in list.iter() {
        let by_name = l.name == wanted;
        if (!by_name && host.is_none()) || l.icon.is_empty() {
            continue; // with a host, only the address decides (a name can be another site's)
        }
        let app = app_url(&l.args);
        if let Some(h) = host {
            let ok = app.as_deref().and_then(crate::icons::site_host).map(|a| a.eq_ignore_ascii_case(h)).unwrap_or(false);
            if !ok {
                continue;
            }
        }
        if l.icon.to_ascii_lowercase().ends_with(".ico") && Path::new(&l.icon).exists() {
            return (Some(l.icon.clone()), None);
        }
        if app.is_some() && (by_name || url.is_none()) {
            url = app;
        }
    }
    (None, url)
}

/// Edge installs some web apps as packages: "<host>-<8 hex>_<publisher hash>!App".
fn is_packaged_web_id(id: &str) -> bool {
    let b = id.as_bytes();
    (0..b.len()).any(|i| {
        b[i] == b'-' && b.len() >= i + 24 && b[i + 1..i + 9].iter().all(|c| c.is_ascii_hexdigit()) && b[i + 9] == b'_' && b[i + 10..i + 23].iter().all(|c| c.is_ascii_alphanumeric()) && b[i + 23] == b'!'
    })
}

fn shortcut_name(target: &str, label: &str) -> String {
    if is_shortcut(target) {
        return Path::new(target).file_stem().map(|s| s.to_string_lossy().to_string()).unwrap_or_default();
    }
    label.to_string()
}

/// True for any installed web app: a web app id, a Start-menu "--app=" shortcut, or a .lnk that starts one. These show
/// their own icon unless the user picks another for them.
pub fn is_web_app(target: &str, label: &str) -> bool {
    if !SPLIT.load(Ordering::Relaxed) {
        return false;
    }
    if !label.is_empty() {
        LABELS.lock().unwrap().insert(target.to_lowercase(), label.to_string());
    }
    let id = id_of_target(target);
    if id.map(|i| is_web_app_id(i) || is_packaged_web_id(i)).unwrap_or(false) {
        return true;
    }
    if is_shortcut(target) {
        let key = target.to_lowercase();
        if let Some((t, v)) = PINNED_LNK.lock().unwrap().get(&key) {
            if t.elapsed().as_secs() < 60 {
                return *v;
            }
        }
        let v = read_lnk(target).map(|(a, _)| is_app_args(&a)).unwrap_or(false);
        PINNED_LNK.lock().unwrap().insert(key, (Instant::now(), v));
        return v;
    }
    if !id.map(|i| starts_ci(i, "Microsoft.AutoGenerated.")).unwrap_or(false) {
        return false;
    }
    let (ico, url) = shortcut_icon(&shortcut_name(target, label), None);
    ico.is_some() || url.is_some()
}

/// A web app's own icon (icon worker threads): the shortcut's .ico, else the icon its window carries, else the cached
/// site icon. A web app id never falls back to the browser's icon. Also draws the Recycle Bin can. None = not ours.
pub fn own_pixels(target: &str) -> Option<Pixels> {
    if super::trash::is_target(target) {
        return super::trash::icon(super::trash::is_full(), 256);
    }
    let label = LABELS.lock().unwrap().get(&target.to_lowercase()).cloned().unwrap_or_default();
    if !is_web_app(target, &label) {
        return None;
    }
    for _ in 0..100 {
        if links().is_some() {
            break;
        }
        std::thread::sleep(std::time::Duration::from_millis(50));
    }
    let id = id_of_target(target);
    let host = id.and_then(|i| i.to_ascii_lowercase().find("._app_").filter(|&p| p > 0).map(|p| i[p + 6..].to_string()));
    let (ico, url) = shortcut_icon(&shortcut_name(target, &label), host.as_deref());
    if let Some(p) = ico.and_then(|f| super::iconart::load_ico(&f)) {
        return Some(p);
    }
    if let Some(p) = id.and_then(|i| find_window(i, false)).and_then(window_icon) {
        return Some(p);
    }
    if let Some(h) = url.as_deref().and_then(crate::icons::site_host) {
        // only an already saved site icon: no network from here
        if let Ok(u) = std::env::var("USERPROFILE") {
            let f = Path::new(&u).join("AppData\\Local\\MacDock\\icons").join(format!("site-{}.png", h));
            if let Some(p) = Pixels::from_file(&f.to_string_lossy()) {
                return Some(p);
            }
        }
    }
    if id.map(is_web_app_id).unwrap_or(false) { crate::icons::logo_pixels() } else { None }
}
