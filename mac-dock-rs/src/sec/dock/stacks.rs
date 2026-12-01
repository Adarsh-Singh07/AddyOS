//! Section "dock" submodule: Downloads stacks (fan / grid / list, src/fan.rs) and dock app folders
//! (popover in src/folderpop.rs). Hooks are called from src/sec/dock.rs; keep their signatures.
//! Window ids here: 187 hidden helper (hover timer, modal actions), 188 open-stack dock tile, 189 drag ghost,
//! 190 "join this folder" highlight. The calls dock.rs makes into this module are listed in
//! scratch/hooks-dock-stacks.md.
#![allow(dead_code)]
use crate::ext::*;
use windows::Win32::Foundation::*;
use windows::Win32::UI::WindowsAndMessaging::*;

pub mod combine;
pub mod folders;
pub mod geom;
pub mod hover;
pub mod loader;
pub mod overlay;
pub mod shellops;

pub const ID_HELPER: isize = 187;
pub const ID_TILE: isize = 188;
pub const ID_GHOST: isize = 189;
pub const ID_HILITE: isize = 190;
/// Posted to the helper window: run the queued modal action (item menu, drag-out, rename) with nothing borrowed.
pub const WM_RUN: u32 = WM_APP + 60;

thread_local! {
    static HELPER: std::cell::Cell<isize> = const { std::cell::Cell::new(0) };
    static QUEUE: std::cell::RefCell<Vec<Box<dyn FnOnce()>>> = std::cell::RefCell::new(Vec::new());
}

/// The hidden helper window (created on first use, UI thread).
pub fn helper() -> HWND {
    let h = HELPER.with(|c| c.get());
    if h != 0 {
        return HWND(h as *mut _);
    }
    let w = crate::win::create(ID_HELPER, false, false, true, false, 0, 0, 1, 1);
    HELPER.with(|c| c.set(w.0 as isize));
    w
}

/// Run `f` from the message loop, so modal loops never start while a dock or popup object is borrowed.
pub fn later(f: impl FnOnce() + 'static) {
    QUEUE.with(|q| q.borrow_mut().push(Box::new(f)));
    unsafe {
        let _ = PostMessageW(Some(helper()), WM_RUN, WPARAM(0), LPARAM(0));
    }
}

pub fn start() {
    unsafe {
        // drag-out from a stack needs OLE (main.rs already put the UI thread in an apartment)
        let _ = windows::Win32::System::Ole::OleInitialize(None);
    }
    helper();
    // keep the "View as" Settings picker in step with fanstyle.txt (shared with the C# dock)
    let a = crate::app();
    let file = crate::fan::style_of(&a.cfg).key();
    if a.cfg.os("fan-style", "fan") != file {
        a.cfg.set_option("fan-style", file);
        a.cfg.reload();
    }
    // warm the stack caches so the first folder click opens with its files already there
    for e in a.cfg.entries.iter() {
        if !folders::is_app_folder(&e.target) {
            let dir = crate::folderpop::resolve(&e.target);
            if std::path::Path::new(&dir).is_dir() {
                loader::prefetch(&dir);
            }
        }
    }
}

pub fn settings_rows(page: u32) -> Vec<Row> {
    if page != 1 {
        return vec![];
    }
    // "Open folder fans on click instead of hover" (fan-click) is already a row of the Dock page itself
    vec![
        Row::Header("Folders"),
        Row::Toggle { label: "Folder stacks", sub: "Folders in the Dock open their newest files", key: "dock-stacks", def: true },
        Row::Pick { label: "View folder stacks as", key: "fan-style" },
        Row::Toggle { label: "App folders (drag one app onto another)", sub: "Rest an app on another to group them", key: "dock-folders", def: true },
        Row::Toggle { label: "Folder colors", sub: "Tint folder icons (right-click a folder)", key: "folder-colors", def: true },
    ]
}

pub fn pick_opts(key: &str) -> &'static [(&'static str, &'static str)] {
    match key {
        "fan-style" => &[("fan", "Fan"), ("grid", "Grid"), ("list", "List")],
        _ => &[],
    }
}

pub fn pick_default(key: &str) -> &'static str {
    match key {
        "fan-style" => "fan",
        _ => "",
    }
}

pub fn option_changed(key: &str) {
    let a = crate::app();
    match key {
        "fan-style" => {
            a.fan.close();
            let s = crate::fan::Style::from_key(&a.cfg.os("fan-style", "fan"));
            crate::fan::write_style(&a.cfg, s);
        }
        "dock-stacks" => {
            if !a.cfg.ob("dock-stacks", true) {
                a.fan.close();
            }
        }
        "folder-colors" => crate::dock::icons_changed(),
        _ => {}
    }
}

pub fn button(_id: &str) {}

pub unsafe fn proc(h: HWND, m: u32, wp: WPARAM, _lp: LPARAM, id: isize) -> Option<LRESULT> {
    match m {
        WM_RUN if id == ID_HELPER => {
            loop {
                let next = QUEUE.with(|q| {
                    let mut q = q.borrow_mut();
                    if q.is_empty() { None } else { Some(q.remove(0)) }
                });
                match next {
                    Some(f) => f(),
                    None => break,
                }
            }
            Some(LRESULT(0))
        }
        WM_TIMER if id == ID_HELPER && wp.0 == hover::TIMER => {
            hover::on_timer(h);
            Some(LRESULT(0))
        }
        WM_MOUSEACTIVATE => Some(LRESULT(MA_NOACTIVATE as isize)),
        WM_ERASEBKGND => Some(LRESULT(1)),
        _ => None,
    }
}

// ---------- calls made by dock.rs ----------

/// The dock's hovered item changed: `Some((target, is_folder_stack))`, or None when nothing is hovered.
pub fn on_hover(item: Option<(&str, bool)>) {
    hover::set(item);
}

/// True while the open stack's dock tile fully covers the folder icon (the dock then skips drawing that icon).
pub fn hides_icon(target: &str) -> bool {
    crate::app().fan.covers(target)
}

/// Folder-stack entries of a folder item's context menu (win::popup_menu items; ids 50..53).
pub fn stack_menu() -> Vec<(u32, String, bool, bool)> {
    let a = crate::app();
    let cur = crate::fan::style_of(&a.cfg);
    use crate::fan::Style;
    vec![
        (0, String::new(), true, false),
        (50, "View as Fan".into(), true, cur == Style::Fan),
        (51, "View as Grid".into(), true, cur == Style::Grid),
        (52, "View as List".into(), true, cur == Style::List),
        (53, "Open on Click (not Hover)".into(), true, a.cfg.ob("fan-click", false)),
    ]
}

/// Handles the ids of `stack_menu` and `folders::menu`; true = it was one of ours.
pub fn menu_command(id: u32, target: &str) -> bool {
    use crate::fan::Style;
    let a = crate::app();
    match id {
        50..=52 => {
            let s = match id {
                50 => Style::Fan,
                51 => Style::Grid,
                _ => Style::List,
            };
            crate::fan::set_style(&mut a.cfg, s);
        }
        53 => {
            let on = a.cfg.ob("fan-click", false);
            a.cfg.set_ob("fan-click", !on);
            a.cfg.reload();
        }
        60 => crate::app().fp.open_folder(target, true),
        61 => {
            let t = target.to_string();
            later(move || folders::rename(&t));
        }
        62 => folders::delete(target),
        _ => return false,
    }
    true
}
