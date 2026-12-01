//! Registration hub for the parallel C# parity port (PARITY-GAPS.md). Each section lives in src/sec/<name>.rs
//! (plus an optional src/sec/<name>/ folder) and is owned by exactly one thread. Shared files (main.rs, settings.rs,
//! island.rs, Cargo.toml, this file) call the sections only through the hooks below, so sections never edit them.
//! Need a new hook, Cargo feature or crate? Ask the owner of ext.rs (the Muelle thread) instead of editing here.
use crate::gfx::Gfx;
use windows::Win32::Foundation::*;

/// A Settings row a section contributes (rendered by settings.rs with the standard look).
pub enum Row {
    Header(&'static str),
    /// On/off option stored under `key` (default `def`).
    Toggle { label: &'static str, sub: &'static str, key: &'static str, def: bool },
    /// Multiple choice; options come from the section's pick_opts(key).
    Pick { label: &'static str, key: &'static str },
    /// Calls the section's button(id).
    Button { label: &'static str, id: &'static str },
}

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum TileSize {
    Small,  // 1x1
    Medium, // 2x1
    Large,  // 2x2
}

pub struct CardCtx {
    pub dark: bool,
    pub s: f32,
    pub accent: u32,
}

/// One Smart Stack tile (C# IslandStackCards*). The stack (sec/stack.rs) lays tiles out in up to 6 rows, picks the
/// size, draws the frame and routes input; a card only draws its content inside `r` = (x, y, w, h).
pub trait Card {
    fn id(&self) -> &'static str;
    fn title(&self) -> String;
    fn sizes(&self) -> &'static [TileSize] {
        &[TileSize::Small, TileSize::Medium]
    }
    fn draw(&mut self, g: &mut Gfx, r: (f32, f32, f32, f32), size: TileSize, ctx: &CardCtx);
    /// Click at (x, y) inside `r`; true = handled.
    fn click(&mut self, _x: f32, _y: f32, _r: (f32, f32, f32, f32), _size: TileSize) -> bool {
        false
    }
    /// Called ~once a second while the stack is open; true = redraw.
    fn tick(&mut self) -> bool {
        false
    }
}

/// Window id ranges (GWLP_USERDATA) per section; main.rs routes them to the section's proc().
pub const ID_STACK: isize = 100; // 100-119
pub const ID_MEDIA: isize = 120; // 120-139
pub const ID_CARDS: isize = 140; // 140-159
pub const ID_CAPTURE: isize = 160; // 160-179
pub const ID_DOCKX: isize = 180; // 180-199
pub const ID_SHELL: isize = 200; // 200-219
/// Timer ids for sections: SetTimer on your own windows only, with ids 1000 + section index * 100 upward.

use crate::sec;

pub fn start() {
    sec::stack::start();
    sec::media::start();
    sec::cards::start();
    sec::capture::start();
    sec::dock::start();
    sec::shell::start();
}

pub fn settings_rows(page: u32) -> Vec<Row> {
    let mut v = sec::shell::settings_rows(page);
    v.extend(sec::dock::settings_rows(page));
    v.extend(sec::stack::settings_rows(page));
    v.extend(sec::media::settings_rows(page));
    v.extend(sec::cards::settings_rows(page));
    v.extend(sec::capture::settings_rows(page));
    v
}

pub fn pick_opts(key: &str) -> &'static [(&'static str, &'static str)] {
    for f in [sec::stack::pick_opts, sec::media::pick_opts, sec::cards::pick_opts, sec::capture::pick_opts, sec::dock::pick_opts, sec::shell::pick_opts] {
        let o = f(key);
        if !o.is_empty() {
            return o;
        }
    }
    &[]
}

pub fn pick_default(key: &str) -> &'static str {
    for f in [sec::stack::pick_default, sec::media::pick_default, sec::cards::pick_default, sec::capture::pick_default, sec::dock::pick_default, sec::shell::pick_default] {
        let o = f(key);
        if !o.is_empty() {
            return o;
        }
    }
    ""
}

pub fn option_changed(key: &str) {
    sec::stack::option_changed(key);
    sec::media::option_changed(key);
    sec::cards::option_changed(key);
    sec::capture::option_changed(key);
    sec::dock::option_changed(key);
    sec::shell::option_changed(key);
}

pub fn button(id: &str) {
    sec::stack::button(id);
    sec::media::button(id);
    sec::cards::button(id);
    sec::capture::button(id);
    sec::dock::button(id);
    sec::shell::button(id);
}

pub fn cards() -> Vec<Box<dyn Card>> {
    let mut v = sec::media::cards();
    v.extend(sec::cards::cards());
    v.extend(sec::capture::cards());
    v.extend(sec::stack::cards());
    v
}

pub unsafe fn proc(h: HWND, m: u32, wp: WPARAM, lp: LPARAM, id: isize) -> Option<LRESULT> {
    unsafe {
        Some(match id {
            100..=119 => sec::stack::proc(h, m, wp, lp, id),
            120..=139 => sec::media::proc(h, m, wp, lp, id),
            140..=159 => sec::cards::proc(h, m, wp, lp, id),
            160..=179 => sec::capture::proc(h, m, wp, lp, id),
            180..=199 => sec::dock::proc(h, m, wp, lp, id),
            200..=219 => sec::shell::proc(h, m, wp, lp, id),
            _ => return None,
        })
    }
}
