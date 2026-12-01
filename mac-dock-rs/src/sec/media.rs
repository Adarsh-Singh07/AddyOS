//! Section "media" of the C# parity port (see PARITY-GAPS.md): Now Playing and lyrics. Owned by one thread: only that
//! thread edits this file and files under src/sec/media/. Hooks are called from src/ext.rs; keep their signatures.
//! The island may also call the pub functions here (see scratch\media-hooks.md).
#![allow(dead_code)]
pub mod audio;
pub mod feed;
pub mod lyrics;
mod sheet;
pub mod ui;

use crate::ext::*;
use crate::gfx::Gfx;
use std::collections::HashSet;
use std::path::PathBuf;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex, OnceLock};

pub use ui::{card_height, draw_pill_lyric, draw_visualizer};

const KEY_CARD: &str = "island-media";
const KEY_STRIP: &str = "island-np-strip";
const KEY_LYRICS: &str = "island-lyrics";
const KEY_PILL: &str = "island-lyrics-pill";
const KEY_ONLINE: &str = "island-lyrics-online";

// Settings mirrored into atomics so workers can read them (Config lives on the UI thread).
static CARD: AtomicBool = AtomicBool::new(true);
static STRIP: AtomicBool = AtomicBool::new(true);
static LYRICS: AtomicBool = AtomicBool::new(true);
static PILL: AtomicBool = AtomicBool::new(true);
static ONLINE: AtomicBool = AtomicBool::new(false);
static DIR: OnceLock<PathBuf> = OnceLock::new();

fn load_settings() {
    let c = &crate::app().cfg;
    let _ = DIR.set(c.dir.clone());
    CARD.store(c.ob(KEY_CARD, true), Ordering::SeqCst);
    STRIP.store(c.ob(KEY_STRIP, true), Ordering::SeqCst);
    LYRICS.store(c.ob(KEY_LYRICS, true), Ordering::SeqCst);
    PILL.store(c.ob(KEY_PILL, true), Ordering::SeqCst);
    ONLINE.store(c.ob(KEY_ONLINE, false), Ordering::SeqCst); // network: off unless switched on
}

pub fn card_on() -> bool {
    CARD.load(Ordering::SeqCst)
}
/// "Now Playing on top": the card pinned above the Smart Stack rows instead of being one of them.
pub fn strip_on() -> bool {
    card_on() && STRIP.load(Ordering::SeqCst) && crate::sec::stack::layout::on()
}
pub fn lyrics_on() -> bool {
    LYRICS.load(Ordering::SeqCst)
}
pub fn pill_lyrics_on() -> bool {
    PILL.load(Ordering::SeqCst)
}

/// The track's lyrics (never blocks); None while both lyrics switches or the online switch are off.
pub fn lyrics_for(m: &feed::Info) -> Option<Arc<lyrics::Lyrics>> {
    if !(lyrics_on() || pill_lyrics_on()) || !ONLINE.load(Ordering::SeqCst) {
        return None;
    }
    Some(lyrics::for_track(&m.title, &m.artist, &m.album, DIR.get()?))
}

/// Under the cover when there are no lyrics to show.
fn lyric_note(m: &feed::Info, l: Option<&lyrics::Lyrics>) -> Option<String> {
    if !lyrics_on() {
        return None;
    }
    if !ONLINE.load(Ordering::SeqCst) {
        return Some("Turn on online lyrics in Settings".into());
    }
    Some(match l?.state {
        lyrics::Kind::Loading => "Searching\u{2026}".into(),
        lyrics::Kind::None => format!("No lyrics found for {}", lyrics::name_of(&m.title)),
        lyrics::Kind::Instrumental => "Instrumental".into(),
        lyrics::Kind::Error => "Lyrics are unavailable right now".into(),
        _ => return None,
    })
}

fn toggle_lyrics() {
    let on = !lyrics_on();
    crate::app().cfg.set_ob(KEY_LYRICS, on);
    LYRICS.store(on, Ordering::SeqCst);
}

// Favourites are kept on this PC (<data>\favorites.txt, "title<tab>artist" per line, shared with the C# dock): the
// Windows media session has no way to like a track.
static FAVORITES: Mutex<Option<HashSet<String>>> = Mutex::new(None);

fn with_favorites<T>(f: impl FnOnce(&mut HashSet<String>) -> T) -> T {
    let mut g = FAVORITES.lock().unwrap_or_else(|e| e.into_inner());
    f(g.get_or_insert_with(|| {
        let text = DIR.get().and_then(|d| std::fs::read_to_string(d.join("favorites.txt")).ok()).unwrap_or_default();
        text.trim_start_matches('\u{feff}').lines().filter(|l| !l.is_empty()).map(String::from).collect()
    }))
}
fn favorite_key(m: &feed::Info) -> String {
    let clean = |s: &str| s.replace(['\t', '\r', '\n'], " ");
    format!("{}\t{}", clean(&m.title), clean(&m.artist))
}
pub fn favorite(m: &feed::Info) -> bool {
    with_favorites(|f| f.contains(&favorite_key(m)))
}
fn favorite_toggle() {
    let (Some(m), Some(dir)) = (feed::info(), DIR.get()) else { return };
    with_favorites(|f| {
        let key = favorite_key(&m);
        if !f.remove(&key) {
            f.insert(key);
        }
        let text: String = f.iter().map(|l| format!("{}\r\n", l)).collect();
        if let Err(e) = std::fs::write(dir.join("favorites.txt"), text) {
            crate::util::log(&format!("Favourites: {}", e));
        }
    });
}

/// Opens the expanded Now Playing (closes it if open). UI thread.
pub fn open_now_playing() {
    sheet::toggle();
}

/// Height the pinned strip takes at scale `s`; 0 when off or nothing is playing.
pub fn strip_height(s: f32) -> f32 {
    if !strip_on() || feed::info().is_none() {
        return 0.0;
    }
    ui::card_height(s) - 8.0 + 10.0 * s + 16.0
}
/// Draws the pinned strip's content in `r` (the caller draws the tile). True while the visualizer moves.
pub fn draw_strip(g: &mut Gfx, r: ui::R, s: f32, alpha: f32) -> bool {
    ui::draw_card(g, r, s, alpha)
}
pub fn click_strip(x: f32, y: f32, r: ui::R, s: f32) -> bool {
    ui::click_card(x, y, r, s)
}

struct NowPlaying {
    s: f32,
    seen: String,
}
impl Card for NowPlaying {
    fn id(&self) -> &'static str {
        "media"
    }
    fn title(&self) -> String {
        "Now Playing".into()
    }
    fn sizes(&self) -> &'static [TileSize] {
        &[TileSize::Medium, TileSize::Large]
    }
    fn draw(&mut self, g: &mut Gfx, r: (f32, f32, f32, f32), _size: TileSize, ctx: &CardCtx) {
        self.s = ctx.s;
        ui::draw_card(g, r, ctx.s, 1.0);
    }
    fn click(&mut self, x: f32, y: f32, r: (f32, f32, f32, f32), _size: TileSize) -> bool {
        ui::click_card(x, y, r, self.s)
    }
    fn tick(&mut self) -> bool {
        let m = feed::info();
        let playing = m.as_ref().map(|m| m.playing).unwrap_or(false);
        let now = m.map(|m| format!("{}\n{}\n{}\n{}", m.title, m.artist, m.playing, m.art.map(|a| Arc::as_ptr(&a) as usize).unwrap_or(0))).unwrap_or_default();
        let changed = now != self.seen;
        self.seen = now;
        playing || changed
    }
}

/// Called once after the dock is shown (UI thread). Start workers here.
pub fn start() {
    load_settings();
    feed::start(card_on);
}
/// Settings rows this section adds to Settings page `page` (0 General, 1 Dock, 2 Menu Bar, 3 Island, 4 Appearance).
pub fn settings_rows(page: u32) -> Vec<Row> {
    if page != 3 {
        return vec![];
    }
    vec![
        Row::Header("Now Playing"),
        Row::Toggle { label: "Now Playing", sub: "Artwork, scrubber and visualizer", key: KEY_CARD, def: true },
        Row::Toggle { label: "Now Playing on top", sub: "Pinned above the Smart Stack", key: KEY_STRIP, def: true },
        Row::Header("Lyrics"),
        Row::Toggle { label: "Lyrics in the expanded card", sub: "Synced lyrics in Now Playing", key: KEY_LYRICS, def: true },
        Row::Toggle { label: "Lyrics in the playing pill", sub: "The line being sung", key: KEY_PILL, def: true },
        Row::Toggle { label: "Fetch lyrics online", sub: "Sends title, artist, album and length to lrclib.net", key: KEY_ONLINE, def: false },
    ]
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
    if key.starts_with("island-") {
        load_settings();
        feed::wake();
    }
}
/// A Settings button with id `id` from settings_rows was pressed (ignore ids that are not ours).
pub fn button(_id: &str) {}
/// Window procedure for windows this section creates with ids in its range (see ext.rs).
pub unsafe fn proc(h: windows::Win32::Foundation::HWND, m: u32, wp: windows::Win32::Foundation::WPARAM, lp: windows::Win32::Foundation::LPARAM, _id: isize) -> windows::Win32::Foundation::LRESULT {
    sheet::proc(h, m, wp, lp)
}
/// Island cards (Smart Stack tiles) this section provides.
pub fn cards() -> Vec<Box<dyn Card>> {
    if !crate::app().cfg.ob(KEY_CARD, true) {
        return vec![];
    }
    vec![Box::new(NowPlaying { s: 1.0, seen: String::new() })]
}
