//! Section "dock" submodule: the C# MinimizedDock, IconChoice, IconFetcher, Pwa, WindowTheme, Trash, SafeDrop and
//! DockDrop ports. Hooks are called from src/sec/dock.rs; keep their signatures. Window ids 194 (hidden worker
//! window), 195 (title bar overlay), 196 (file drop highlight).
#![allow(dead_code)]
use crate::ext::*;
use std::sync::atomic::{AtomicIsize, Ordering};
use windows::Win32::Foundation::*;
use windows::Win32::UI::Accessibility::{SetWinEventHook, HWINEVENTHOOK};
use windows::Win32::UI::WindowsAndMessaging::*;

pub mod drop;
pub mod fetch;
pub mod iconart;
pub mod mindock;
pub mod pwa;
pub mod theme;
pub mod trash;

pub const ID_HOST: isize = 194;
pub const ID_CAPTION: isize = 195;
pub const ID_DROPHOT: isize = 196;

/// Messages posted to the worker window (UI thread).
pub const MSG_REFRESH: u32 = WM_APP + 30; // new snapshot / files deleted: rebuild the dock
pub const MSG_ICONS: u32 = WM_APP + 31; // web app shortcuts were read: reload icons
pub const MSG_THEME_EVENT: u32 = WM_APP + 32; // wParam = window, lParam = WinEvent id
pub const MSG_THEME_FRAME: u32 = WM_APP + 33; // vsync step of the traffic light fade
pub const MSG_FETCHED: u32 = WM_APP + 34; // macosicons.com lookup finished

const T_TRACK: usize = 1494;
static HOST: AtomicIsize = AtomicIsize::new(0);

pub use iconart::icon_file;
pub use mindock::tile as minimized_tile;
pub use pwa::own_pixels;

/// Post to the worker window from any thread.
pub fn post(msg: u32, wp: usize, lp: isize) {
    let h = HOST.load(Ordering::SeqCst);
    if h != 0 {
        unsafe {
            let _ = PostMessageW(Some(HWND(h as *mut _)), msg, WPARAM(wp), LPARAM(lp));
        }
    }
}

unsafe extern "system" fn on_minimize(_h: HWINEVENTHOOK, _ev: u32, hwnd: HWND, id_obj: i32, _c: i32, _t: u32, _ms: u32) {
    if id_obj == 0 && !hwnd.is_invalid() && mindock::on() {
        mindock::capture(hwnd.0 as isize, false);
    }
}

pub fn start() {
    let h = crate::win::create(ID_HOST, false, false, true, true, 0, 0, 1, 1);
    HOST.store(h.0 as isize, Ordering::SeqCst);
    let cfg = &crate::app().cfg;
    mindock::set_on(cfg.ob("minimize-to-dock", true));
    pwa::set_split(cfg.ob("web-app-split", true));
    unsafe {
        // C# refresh timer: front window snapshot and pruning every 2 s
        SetTimer(Some(h), T_TRACK, 2000, None);
        // EVENT_SYSTEM_MINIMIZESTART, out of context (no injection)
        SetWinEventHook(0x16, 0x16, None, Some(on_minimize), 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
    }
    pwa::rescan();
    drop::attach();
    if crate::app().cfg.ob("traffic-lights", false) {
        theme::install();
    }
}

/// Restores everything this module changed in other processes' windows (call on quit).
pub fn shutdown() {
    theme::uninstall();
    drop::detach();
}

pub fn settings_rows(page: u32) -> Vec<Row> {
    match page {
        1 => vec![
            Row::Header("Window previews and Dock drops"),
            Row::Pick { label: "Show window previews", key: "window-preview-trigger" },
            Row::Toggle { label: "Only preview apps with multiple windows", sub: "A single window is not previewed", key: "preview-multi-only", def: true },
            Row::Toggle { label: "Drop files on Dock icons", sub: "Open with an app, move or copy into a folder, or bin them", key: "dock-file-drop", def: true },
            Row::Toggle { label: "Quick empty Recycle Bin", sub: "Middle-click or Ctrl/Shift-click the Trash (asks first)", key: "trash-gestures", def: true },
            Row::Toggle { label: "Web apps get their own Dock icons", sub: "Installed Brave, Edge and Chrome apps stay apart from the browser", key: "web-app-split", def: true },
        ],
        4 => vec![
            Row::Header("App icons"),
            Row::Toggle { label: "Use original app icons", sub: "Per-app choices (right-click an app, Icon) still win", key: "original-icons", def: false },
            Row::Toggle { label: "Allow macosicons.com downloads", sub: "Network access, only when you press Find below", key: "macosicons", def: false },
            Row::Button { label: "Set the macosicons.com API key...", id: "dockx-iconkey" },
            Row::Button { label: "Find macOS icons for Dock apps...", id: "dockx-findicons" },
            Row::Header("Window title bars"),
            Row::Toggle { label: "macOS traffic light title bars", sub: "Restyles other apps' title bars; undone when switched off", key: "traffic-lights", def: false },
        ],
        _ => vec![],
    }
}
pub fn pick_opts(key: &str) -> &'static [(&'static str, &'static str)] {
    match key {
        "window-preview-trigger" => &[("hover", "On hover"), ("click", "On click")],
        _ => &[],
    }
}
pub fn pick_default(key: &str) -> &'static str {
    match key {
        "window-preview-trigger" => "hover",
        _ => "",
    }
}
pub fn option_changed(key: &str) {
    let a = crate::app();
    match key {
        "minimize-to-dock" => mindock::set_on(a.cfg.ob(key, true)),
        "original-icons" => crate::dock::icons_changed(),
        "web-app-split" => {
            pwa::set_split(a.cfg.ob(key, true));
            crate::dock::icons_changed();
        }
        "traffic-lights" => {
            if a.cfg.ob(key, false) {
                theme::install();
            } else {
                theme::uninstall();
            }
        }
        "window-preview-trigger" | "preview-multi-only" => a.preview.hide(),
        _ => {}
    }
}
pub fn button(id: &str) {
    match id {
        "dockx-iconkey" => fetch::ask_key(),
        "dockx-findicons" => fetch::find_icons(),
        _ => {}
    }
}
pub unsafe fn proc(h: HWND, m: u32, wp: WPARAM, lp: LPARAM, id: isize) -> Option<LRESULT> {
    match id {
        ID_CAPTION => theme::proc(h, m, wp, lp),
        ID_HOST => {
            match m {
                WM_TIMER if wp.0 == T_TRACK => {
                    mindock::track();
                    mindock::prune();
                    theme::watch_theme();
                }
                MSG_REFRESH => {
                    crate::refresh_windows();
                    crate::app().dock.dirty();
                }
                MSG_ICONS => crate::dock::icons_changed(),
                MSG_THEME_EVENT => theme::on_event(wp.0 as isize, lp.0 as u32),
                MSG_THEME_FRAME => theme::frame(),
                MSG_FETCHED => fetch::finished(),
                // MacDock never quits because another app closed
                WM_CLOSE => {}
                _ => return None,
            }
            Some(LRESULT(0))
        }
        _ => None,
    }
}
