//! Screen geometry of dock items, read from the dock window rectangle and the public layout of its items
//! (margin 8 and vertical pad 8 at 96 DPI, as dock.rs lays them out).
use windows::Win32::Foundation::*;
use windows::Win32::Graphics::Gdi::*;
use windows::Win32::UI::WindowsAndMessaging::GetWindowRect;

pub fn norm(target: &str) -> String {
    crate::folderpop::resolve(&crate::util::expand_env(target)).trim_end_matches('\\').to_lowercase()
}

/// Dock window rectangle on screen.
pub fn dock_rect() -> RECT {
    let mut r = RECT::default();
    unsafe {
        let _ = GetWindowRect(crate::app().dock.hwnd, &mut r);
    }
    r
}

/// Screen y of the bottom edge of a resting (not bouncing) dock icon.
pub fn icon_bottom() -> f32 {
    dock_rect().bottom as f32 - 16.0 * crate::app().scale
}

/// (left, top, size) on screen of the dock item showing `target`.
pub fn icon_rect(target: &str) -> Option<(f32, f32, f32)> {
    let want = norm(target);
    let it = crate::app().dock.items.iter().find(|i| !i.leaving && i.sz >= 1.0 && norm(&i.target) == want)?;
    let r = dock_rect();
    Some((r.left as f32 + it.x, icon_bottom() - it.sz, it.sz))
}

/// C# CardAnchorY: above the hover label of the fully magnified icon.
pub fn card_anchor(target: &str) -> Option<(f32, f32)> {
    let (l, t, sz) = icon_rect(target)?;
    let a = crate::app();
    let s = a.scale;
    let full = icon_bottom() - a.cfg.s.size as f32 * s * a.cfg.s.magnify.max(1.0);
    let top = t.min(full);
    Some((l + sz / 2.0, (top - (36.0 * s).round()).round() - (8.0 * s).round()))
}

/// (monitor rectangle, work area) of the monitor at a screen point.
pub fn monitor_at(x: i32, y: i32) -> (RECT, RECT) {
    unsafe {
        let m = MonitorFromPoint(POINT { x, y }, MONITOR_DEFAULTTONEAREST);
        let mut mi = MONITORINFO { cbSize: std::mem::size_of::<MONITORINFO>() as u32, ..Default::default() };
        let _ = GetMonitorInfoW(m, &mut mi);
        (mi.rcMonitor, mi.rcWork)
    }
}
