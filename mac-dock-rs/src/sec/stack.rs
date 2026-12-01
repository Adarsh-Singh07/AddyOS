//! Section "stack" of the C# parity port (see PARITY-GAPS.md): the island Smart Stack core. Owned by one thread: only
//! that thread edits this file and files under src/sec/stack/. Hooks are called from src/ext.rs; keep their signatures.
//! Other sections use `crate::sec::stack::textbox::TextBox` for the island's text fields.
pub mod layout;
pub mod textbox;
pub mod theme;
pub mod view;
mod demo;

use crate::ext::*;

/// (id, title) of every card, with the Settings keys leaked once (Row needs 'static strings).
struct Known {
    id: &'static str,
    title: &'static str,
    show_key: &'static str,
    place_key: &'static str,
}
static KNOWN: std::sync::Mutex<Vec<Known>> = std::sync::Mutex::new(Vec::new());

fn leak(s: String) -> &'static str {
    Box::leak(s.into_boxed_str())
}
fn register(cards: Vec<(String, String)>) {
    let mut k = KNOWN.lock().unwrap_or_else(|e| e.into_inner());
    *k = cards.into_iter().map(|(id, title)| Known { show_key: leak(format!("island-card-{id}")), place_key: leak(format!("island-place-{id}")), id: leak(id), title: leak(title) }).collect();
}

/// Called once after the dock is shown (UI thread). Start workers here.
pub fn start() {
    crate::app().island.stack.load();
}
/// Settings rows this section adds to Settings page `page` (0 General, 1 Dock, 2 Menu Bar, 3 Island, 4 Appearance).
pub fn settings_rows(page: u32) -> Vec<Row> {
    if page != 3 {
        return vec![];
    }
    let mut v = vec![
        Row::Header("Smart Stack"),
        Row::Toggle { label: "Smart Stack", sub: "Swipe between cards; hold one to edit", key: "island-stack", def: true },
        Row::Pick { label: "Tile size", key: "island-tile-size" },
        Row::Pick { label: "Widget rows", key: "island-rows" },
        Row::Button { label: "Reset card order", id: "island-order-reset" },
    ];
    let known = KNOWN.lock().unwrap_or_else(|e| e.into_inner());
    if !known.is_empty() {
        v.push(Row::Header("Cards"));
    }
    for c in known.iter() {
        v.push(Row::Toggle { label: c.title, sub: "Show in the Smart Stack", key: c.show_key, def: layout::shown(c.id) });
        if layout::requested_rows() > 1 {
            v.push(Row::Pick { label: c.title, key: c.place_key });
        }
    }
    v
}
/// Choices for a Settings picker key this section owns ("" / empty when not ours).
pub fn pick_opts(key: &str) -> &'static [(&'static str, &'static str)] {
    const ROWS: &[(&str, &str)] = &[("1", "1 row"), ("2", "2 rows"), ("3", "3 rows"), ("4", "4 rows"), ("5", "5 rows"), ("6", "6 rows")];
    const PLACE: &[(&str, &str)] = &[("1", "Row 1"), ("2", "Row 2"), ("3", "Row 3"), ("4", "Row 4"), ("5", "Row 5"), ("6", "Row 6")];
    match key {
        "island-tile-size" => &[("medium", "Medium"), ("large", "Large"), ("small", "Small")],
        "island-rows" => ROWS,
        k if k.starts_with("island-place-") => &PLACE[..layout::requested_rows()],
        _ => &[],
    }
}
pub fn pick_default(key: &str) -> &'static str {
    match key {
        "island-tile-size" => "medium",
        "island-rows" => "1",
        k => match k.strip_prefix("island-place-") {
            Some(id) => ["1", "2", "3", "4", "5", "6"][layout::row_of(id, layout::requested_rows())],
            None => "",
        },
    }
}
/// A Settings option changed (any key; ignore keys that are not ours).
pub fn option_changed(key: &str) {
    if !(key.starts_with("island-") || key == "accent") {
        return;
    }
    let known = |id: &str| KNOWN.lock().unwrap_or_else(|e| e.into_inner()).iter().any(|c| c.id == id);
    if let Some(id) = key.strip_prefix("island-card-").filter(|id| known(id)) {
        layout::set_shown(id, crate::app().cfg.ob(key, true));
    }
    if let Some(id) = key.strip_prefix("island-place-").filter(|id| known(id)) {
        if let Some(row) = crate::app().cfg.get_opt(key).and_then(|v| v.parse::<usize>().ok()) {
            layout::set_row(id, row.saturating_sub(1));
            // the row lists are the setting; the pick reads its value back from them
            layout::store(&[(key.to_string(), String::new())]);
        }
    }
    crate::app().island.stack.invalidate();
}
/// A Settings button with id `id` from settings_rows was pressed (ignore ids that are not ours).
pub fn button(id: &str) {
    if id == "island-order-reset" {
        layout::store(&[("island-card-order".into(), "-".into())]);
        crate::app().island.stack.invalidate();
    }
}
/// Window procedure for windows this section creates with ids in its range (see ext.rs).
pub unsafe fn proc(h: windows::Win32::Foundation::HWND, m: u32, wp: windows::Win32::Foundation::WPARAM, lp: windows::Win32::Foundation::LPARAM, _id: isize) -> windows::Win32::Foundation::LRESULT {
    unsafe { windows::Win32::UI::WindowsAndMessaging::DefWindowProcW(h, m, wp, lp) }
}
/// Island cards (Smart Stack tiles) this section provides.
pub fn cards() -> Vec<Box<dyn Card>> {
    demo::cards()
}
