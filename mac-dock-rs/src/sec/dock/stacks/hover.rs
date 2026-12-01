//! Hover-to-open of folder stacks, as the C# dock's Step(): 120 ms of rest on a folder (cursor under 4 px per
//! 80 ms), at once right after another popup closed or when moving straight over from an open unpinned stack.
use std::cell::RefCell;
use std::time::Instant;
use windows::Win32::Foundation::*;
use windows::Win32::UI::WindowsAndMessaging::{KillTimer, SetTimer};

pub const TIMER: usize = 1410;

struct State {
    target: Option<(String, bool)>,
    changed: bool,
    since: Option<Instant>, // None = already used for this hover
    speed_at: Instant,
    speed_pt: (i32, i32),
    slow: bool,
}

thread_local! {
    static STATE: RefCell<Option<State>> = const { RefCell::new(None) };
    static LAST_CLOSE: std::cell::Cell<Option<Instant>> = const { std::cell::Cell::new(None) };
}

/// A stack or folder popover just closed.
pub fn popup_closed() {
    LAST_CLOSE.with(|c| c.set(Some(Instant::now())));
}

pub fn set(item: Option<(&str, bool)>) {
    let target = item.map(|(t, f)| (t.to_string(), f));
    if let Some((t, true)) = &target {
        super::loader::prefetch(&crate::folderpop::resolve(t));
    }
    STATE.with(|s| {
        let mut s = s.borrow_mut();
        let st = s.get_or_insert_with(|| State { target: None, changed: false, since: None, speed_at: Instant::now(), speed_pt: (0, 0), slow: true });
        if st.target == target {
            return;
        }
        st.target = target;
        st.changed = true;
        st.since = Some(Instant::now());
    });
    unsafe {
        SetTimer(Some(super::helper()), TIMER, 15, None);
    }
}

pub fn on_timer(h: HWND) {
    let p = crate::sys::cursor_pos();
    let step = STATE.with(|s| {
        let mut s = s.borrow_mut();
        let st = s.as_mut()?;
        if st.speed_at.elapsed().as_millis() >= 80 {
            st.slow = (p.x - st.speed_pt.0).abs() + (p.y - st.speed_pt.1).abs() < 4;
            st.speed_pt = (p.x, p.y);
            st.speed_at = Instant::now();
            if !st.slow && st.since.is_some() {
                st.since = Some(Instant::now());
            }
        }
        let changed = std::mem::take(&mut st.changed);
        Some((st.target.clone(), changed, st.since, st.slow))
    });
    let Some((target, changed, since, slow)) = step else { return };
    let Some((t, is_folder)) = target else {
        unsafe {
            let _ = KillTimer(Some(h), TIMER);
        }
        return;
    };
    let a = crate::app();
    let click_mode = a.cfg.ob("fan-click", false);
    let may_open = is_folder && !click_mode && a.cfg.ob("dock-stacks", true) && !a.dock.dragging() && !a.fp.visible;
    if a.fan.visible {
        // moving straight from one icon to the next swaps the popup at once
        if changed && !a.fan.pinned && !a.fan.is_for(&t) {
            a.fan.close();
            if may_open {
                used();
                a.fan.open_hover(&t);
            }
        }
        return;
    }
    if !may_open {
        return;
    }
    let Some(since) = since else { return };
    let just_closed = LAST_CLOSE.with(|c| c.get()).map(|i| i.elapsed().as_millis() < 120).unwrap_or(false);
    if (since.elapsed().as_millis() > 120 || just_closed) && slow {
        used();
        a.fan.open_hover(&t);
    }
}

fn used() {
    STATE.with(|s| {
        if let Some(st) = s.borrow_mut().as_mut() {
            st.since = None;
        }
    });
}
