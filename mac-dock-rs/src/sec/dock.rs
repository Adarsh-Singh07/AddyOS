//! Section "dock" of the C# parity port (see PARITY-GAPS.md). Owned by one thread: only that thread edits this file
//! and files under src/sec/dock/. Hooks are called from src/ext.rs; keep their signatures.
//! Window ids: widgets 180-186, stacks (folders/fan) 187-193, extras 194-199.
#![allow(unused)]
use crate::ext::*;
use windows::Win32::Foundation::*;

pub mod extras;
pub mod stacks;
pub mod widgets;

/// Called once after the dock is shown (UI thread). Start workers here.
pub fn start() {
    widgets::start();
    stacks::start();
    extras::start();
}
/// Settings rows this section adds to Settings page `page` (0 General, 1 Dock, 2 Menu Bar, 3 Island, 4 Appearance).
pub fn settings_rows(page: u32) -> Vec<Row> {
    let mut v = stacks::settings_rows(page);
    v.extend(extras::settings_rows(page));
    v.extend(widgets::settings_rows(page));
    v
}
/// Choices for a Settings picker key this section owns ("" / empty when not ours).
pub fn pick_opts(key: &str) -> &'static [(&'static str, &'static str)] {
    for f in [widgets::pick_opts, stacks::pick_opts, extras::pick_opts] {
        let o = f(key);
        if !o.is_empty() {
            return o;
        }
    }
    &[]
}
pub fn pick_default(key: &str) -> &'static str {
    for f in [widgets::pick_default, stacks::pick_default, extras::pick_default] {
        let o = f(key);
        if !o.is_empty() {
            return o;
        }
    }
    ""
}
/// A Settings option changed (any key; ignore keys that are not ours).
pub fn option_changed(key: &str) {
    widgets::option_changed(key);
    stacks::option_changed(key);
    extras::option_changed(key);
}
/// A Settings button with id `id` from settings_rows was pressed (ignore ids that are not ours).
pub fn button(id: &str) {
    widgets::button(id);
    stacks::button(id);
    extras::button(id);
}
/// Window procedure for windows this section creates with ids in its range (see ext.rs).
pub unsafe fn proc(h: HWND, m: u32, wp: WPARAM, lp: LPARAM, id: isize) -> LRESULT {
    unsafe {
        let r = match id {
            180..=186 => widgets::proc(h, m, wp, lp, id),
            187..=193 => stacks::proc(h, m, wp, lp, id),
            _ => extras::proc(h, m, wp, lp, id),
        };
        r.unwrap_or_else(|| windows::Win32::UI::WindowsAndMessaging::DefWindowProcW(h, m, wp, lp))
    }
}
/// Island cards (Smart Stack tiles) this section provides.
pub fn cards() -> Vec<Box<dyn Card>> { vec![] }
