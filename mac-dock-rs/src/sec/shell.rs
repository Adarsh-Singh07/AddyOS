//! Section "shell" of the C# parity port (see PARITY-GAPS.md). Owned by one thread: only that thread edits this file
//! and files under src/sec/shell/. Hooks are called from src/ext.rs; keep their signatures.
use crate::ext::*;
use crate::gfx::{argb, Gfx};
use crate::util::{pw, wide};
use std::sync::atomic::{AtomicBool, AtomicIsize, Ordering};
use windows::Win32::Foundation::{HWND, LPARAM, LRESULT, WPARAM};
use windows::Win32::System::Registry::*;
use windows::Win32::UI::WindowsAndMessaging::*;

pub mod batterysaver;
pub mod nightlight;
pub mod taskguard;

const ADVANCED: &str = "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced";
const PERSONALIZE: &str = "Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize";

static TIMER_WND: AtomicIsize = AtomicIsize::new(0);
static TIP_WND: AtomicIsize = AtomicIsize::new(0);
static SETTINGS_OPEN: AtomicBool = AtomicBool::new(false);

fn reg_u32(key: &str, name: &str, def: u32) -> u32 {
    let (k, n) = (wide(key), wide(name));
    let (mut v, mut size) = (0u32, 4u32);
    let r = unsafe { RegGetValueW(HKEY_CURRENT_USER, pw(&k), pw(&n), RRF_RT_REG_DWORD, None, Some(&mut v as *mut _ as *mut _), Some(&mut size)) };
    if r.is_ok() {
        v
    } else {
        def
    }
}

/// Writes an Explorer option and tells open windows to re-read it.
fn set_explorer(name: &str, v: u32) {
    let (k, n, what) = (wide(ADVANCED), wide(name), wide("ShellState"));
    unsafe {
        let _ = RegSetKeyValueW(HKEY_CURRENT_USER, pw(&k), pw(&n), REG_DWORD.0, Some(&v as *const _ as *const _), 4);
        let mut res = 0usize;
        let _ = SendMessageTimeoutW(HWND(0xFFFF as *mut _), WM_SETTINGCHANGE, WPARAM(0), LPARAM(what.as_ptr() as isize), SMTO_ABORTIFHUNG, 500, Some(&mut res));
    }
}

/// Settings toggles that mirror Windows state: copy the real state into the config so the switch shows it.
fn sync(with_task: bool) {
    let a = crate::app();
    let mut want = vec![
        ("sys-ext", reg_u32(ADVANCED, "HideFileExt", 1) == 0),
        ("sys-hidden", reg_u32(ADVANCED, "Hidden", 2) == 1),
        ("sys-saver", batterysaver::is_on()),
    ];
    if let Some(on) = nightlight::is_on() {
        want.push(("sys-nightlight", on));
    }
    if with_task {
        want.push(("login-task", taskguard::login_on()));
    }
    let mut changed = false;
    for (k, v) in want {
        if a.cfg.get_opt(k).is_none() || a.cfg.ob(k, false) != v {
            a.cfg.set_ob(k, v);
            a.cfg.reload();
            changed = true;
        }
    }
    if changed && a.set.visible {
        a.set.redraw_look();
    }
}

/// "Match Windows appearance": follow AppsUseLightTheme.
fn follow_theme() {
    let a = crate::app();
    if !a.cfg.ob("theme-system", false) {
        return;
    }
    let dark = reg_u32(PERSONALIZE, "AppsUseLightTheme", 1) == 0;
    if dark != a.cfg.s.dark {
        a.cfg.s.dark = dark;
        a.cfg.set_option("theme", if dark { "dark" } else { "light" });
        a.cfg.reload();
        crate::win::enable_dark_menus(dark);
        a.dock.apply_theme();
        a.bar.apply_theme(dark);
        a.bar.dirty();
        a.set.redraw_look();
    }
}

/// Called once after the dock is shown (UI thread). Start workers here.
pub fn start() {
    let h = crate::win::create(ID_SHELL + 1, false, false, true, false, 0, 0, 1, 1);
    TIMER_WND.store(h.0 as isize, Ordering::SeqCst);
    unsafe {
        SetTimer(Some(h), 1500, 1000, None);
    }
    follow_theme();
}

/// Settings rows this section adds to Settings page `page` (0 General, 1 Dock, 2 Menu Bar, 3 Island, 4 Appearance,
/// 5 About).
pub fn settings_rows(page: u32) -> Vec<Row> {
    let toggle = |label, sub, key, def| Row::Toggle { label, sub, key, def };
    let button = |label, id| Row::Button { label, id };
    match page {
        0 => vec![
            Row::Header("Startup"),
            toggle("Open MacDock at login (MacDockGuard task)", "One at-logon task; never replaces another install's task", "login-task", false),
            Row::Header("Display and power"),
            toggle("Night light", "Windows' own Night light", "sys-nightlight", false),
            toggle("Battery Saver", "Runs while the PC is on battery", "sys-saver", false),
            Row::Header("File Explorer"),
            toggle("Show file name extensions", "Open windows update after F5", "sys-ext", false),
            toggle("Show hidden files and folders", "Open windows update after F5", "sys-hidden", false),
            Row::Header("Windows settings"),
            button("Display...", "sys-display"),
            button("Sound...", "sys-sound"),
            button("Network and Wi-Fi...", "sys-network"),
            button("Bluetooth and devices...", "sys-bluetooth"),
            button("Power and battery...", "sys-power"),
            button("Personalization...", "sys-personal"),
            button("Apps...", "sys-apps"),
            button("Accounts...", "sys-accounts"),
            button("Time and language...", "sys-time"),
            button("Notifications...", "sys-notif"),
            button("Privacy and security...", "sys-privacy"),
            button("Windows Update...", "sys-update"),
            Row::Header("Backup and advanced"),
            button("Back up settings", "shell-backup"),
            button("Open data folder", "shell-data"),
            button("Quit MacDock", "shell-quit"),
        ],
        2 => vec![toggle("Show app names when pointing at the privacy dots", "Hover tooltip for the microphone and camera dots", "bar-privacy-tip", true)],
        4 => vec![toggle("Match Windows appearance", "Dark or light follows Windows", "theme-system", false)],
        5 => vec![button("Check for updates (opens GitHub in the browser)", "shell-updates"), button("This PC: About (Windows Settings)", "sys-about")],
        _ => vec![],
    }
}
/// Choices for a Settings picker key this section owns ("" / empty when not ours).
pub fn pick_opts(_key: &str) -> &'static [(&'static str, &'static str)] {
    &[]
}
pub fn pick_default(_key: &str) -> &'static str {
    ""
}

/// A Settings option changed (any key; ignore keys that are not ours).
pub fn option_changed(key: &str) {
    let a = crate::app();
    let on = a.cfg.ob(key, false);
    match key {
        "login-task" => {
            let r = if a.test { Err("test run: the task is left unchanged".to_string()) } else { taskguard::set_login(on) };
            if let Err(e) = r {
                crate::util::log(&format!("login task: {}", e));
                sync(true);
            }
        }
        "sys-nightlight" => nightlight::set_async(on),
        "sys-saver" => batterysaver::set_async(on),
        "sys-ext" => set_explorer("HideFileExt", if on { 0 } else { 1 }),
        "sys-hidden" => set_explorer("Hidden", if on { 1 } else { 2 }),
        "theme-system" => follow_theme(),
        // stop the 20-minute fetch as soon as the readout is off (no network call unless enabled)
        "stats-weather" => {
            if !on {
                crate::status::WEATHER_ON.store(false, Ordering::Relaxed);
            }
        }
        "bar-privacy-tip" => hide_tip(),
        _ => {}
    }
}

fn backup() {
    let dir = crate::app().cfg.dir.clone();
    let stamp = std::time::SystemTime::now().duration_since(std::time::UNIX_EPOCH).map(|d| d.as_secs()).unwrap_or(0);
    let to = dir.join("backups").join(format!("settings-{}", stamp));
    let copy = || -> std::io::Result<()> {
        std::fs::create_dir_all(to.join("icons"))?;
        for f in ["dock.txt", "iconmap.txt", "docksize.txt"] {
            if dir.join(f).is_file() {
                std::fs::copy(dir.join(f), to.join(f))?;
            }
        }
        if let Ok(rd) = std::fs::read_dir(dir.join("icons")) {
            for e in rd.flatten().filter(|e| e.path().is_file()) {
                std::fs::copy(e.path(), to.join("icons").join(e.file_name()))?;
            }
        }
        Ok(())
    };
    match copy() {
        Ok(()) => crate::sys::shell_open(&to.to_string_lossy()),
        Err(e) => crate::util::log(&format!("backup: {}", e)),
    }
}

/// A Settings button with id `id` from settings_rows was pressed (ignore ids that are not ours).
pub fn button(id: &str) {
    let page = match id {
        "sys-display" => "ms-settings:display",
        "sys-sound" => "ms-settings:sound",
        "sys-network" => "ms-settings:network",
        "sys-bluetooth" => "ms-settings:bluetooth",
        "sys-power" => "ms-settings:powersleep",
        "sys-personal" => "ms-settings:personalization",
        "sys-apps" => "ms-settings:appsfeatures",
        "sys-accounts" => "ms-settings:yourinfo",
        "sys-time" => "ms-settings:dateandtime",
        "sys-notif" => "ms-settings:notifications",
        "sys-privacy" => "ms-settings:privacy",
        "sys-update" => "ms-settings:windowsupdate",
        "sys-about" => "ms-settings:about",
        "shell-updates" => "https://github.com/gadgetcue/MacDock/releases/latest",
        "shell-backup" => return backup(),
        "shell-data" => {
            let d = crate::app().cfg.dir.clone();
            return crate::sys::shell_open(&d.to_string_lossy());
        }
        "shell-quit" => return crate::quit(),
        _ => return,
    };
    crate::sys::shell_open(page);
}

/// Small dark label centred under (cx, top), click-through (menu bar tooltips).
pub fn show_tip(text: &str, cx: i32, top: i32) {
    let s = crate::app().scale;
    let lines: Vec<&str> = text.lines().collect();
    if lines.is_empty() {
        return;
    }
    let Some(mut probe) = Gfx::new(1, 1) else { return };
    let tw = lines.iter().map(|l| probe.measure(l, 12.0 * s, false)).fold(0.0f32, f32::max);
    let (w, h) = ((tw + 20.0 * s).ceil() as i32, (lines.len() as f32 * 18.0 * s + 10.0 * s).ceil() as i32);
    let Some(mut g) = Gfx::new(w, h) else { return };
    g.clear(0);
    g.fill_round(0.0, 0.0, w as f32, h as f32, 8.0 * s, argb(235, 36, 36, 40));
    for (i, l) in lines.iter().enumerate() {
        g.text(l, 10.0 * s, 5.0 * s + i as f32 * 18.0 * s, tw + 2.0, 18.0 * s, 12.0 * s, false, 0, true, false, argb(255, 245, 245, 247));
    }
    let mut hw = HWND(TIP_WND.load(Ordering::SeqCst) as *mut _);
    if hw.is_invalid() {
        hw = crate::win::create(ID_SHELL, true, true, true, true, 0, 0, 10, 10);
        TIP_WND.store(hw.0 as isize, Ordering::SeqCst);
    }
    let scr = crate::sys::screen_rect();
    let x = (cx - w / 2).clamp(scr.left + 4, (scr.right - w - 4).max(scr.left + 4));
    g.present_layered(hw, x, top + (4.0 * s) as i32, 255);
    crate::win::set_pos(hw, x, top + (4.0 * s) as i32, w, h, Some(HWND_TOPMOST), SWP_NOACTIVATE);
    crate::win::show_noactivate(hw);
}

pub fn hide_tip() {
    let hw = HWND(TIP_WND.load(Ordering::SeqCst) as *mut _);
    if !hw.is_invalid() {
        crate::win::hide(hw);
    }
}

/// Window procedure for windows this section creates with ids in its range (see ext.rs).
pub unsafe fn proc(h: HWND, m: u32, wp: WPARAM, lp: LPARAM, id: isize) -> LRESULT {
    if id == ID_SHELL + 1 && m == WM_TIMER {
        follow_theme();
        let open = crate::app().set.visible;
        let was = SETTINGS_OPEN.swap(open, Ordering::SeqCst);
        if open {
            sync(!was);
        }
        return LRESULT(0);
    }
    unsafe { DefWindowProcW(h, m, wp, lp) }
}
/// Island cards (Smart Stack tiles) this section provides.
pub fn cards() -> Vec<Box<dyn Card>> {
    vec![]
}
