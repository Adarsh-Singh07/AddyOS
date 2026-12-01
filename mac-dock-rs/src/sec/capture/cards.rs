//! Smart Stack tiles of this section: Screenshot, Screen recording, Quick Note, Reminders, File shelf, Downloads,
//! Recent screenshots, Reduce size and Convert. Cards draw at (0, 0, w, h) and are cached by the stack.
use super::files::{self, SHELF};
use super::popup::{self, Action};
use super::shot::{self, ShotKind};
use super::{imaging, notes, util};
use crate::ext::{Card, CardCtx, TileSize};
use crate::gfx::*;
use std::collections::HashMap;
use std::path::PathBuf;
use std::time::{Instant, SystemTime};

type R = (f32, f32, f32, f32);
const WHITE: u32 = 0xFFFFFFFF;
const GRAY: u32 = 0x96FFFFFF;
const BLUE: u32 = 0xFF0A84FF;
const BTN: u32 = 0x2CFFFFFF;
const SIZES: &[TileSize] = &[TileSize::Medium, TileSize::Large];

#[derive(Clone)]
enum Hit {
    Shoot(ShotKind),
    Delay,
    Dest,
    Preview(Action),
    PreviewClose,
    PreviewOpen,
    Record,
    NoteClear,
    NoteCopy,
    NoteType,
    NewReminder,
    RemoveReminder(usize),
    ShelfRemove(String),
    ShelfClear,
    ShelfShare,
    Download(usize),
    Strip(PathBuf),
    StripShare(PathBuf),
    ImgFormat,
    ImgA4,
    ImgKb,
    ImgSize,
    ImgCrop,
    ImgPick(bool),
}
#[derive(Default)]
struct Hits(Vec<(R, Hit)>);
impl Hits {
    fn add(&mut self, r: R, h: Hit) {
        self.0.push((r, h));
    }
    /// Later hits sit on top.
    fn at(&self, x: f32, y: f32) -> Option<Hit> {
        self.0.iter().rev().find(|(r, _)| x >= r.0 && x < r.0 + r.2 && y >= r.1 && y < r.1 + r.3).map(|h| h.1.clone())
    }
}

fn header(g: &mut Gfx, r: R, s: f32, title: &str, color: u32) {
    g.fill_circle(r.0 + 24.0 * s, r.1 + 17.0 * s, 4.0 * s, color);
    g.text(title, r.0 + 34.0 * s, r.1 + 6.0 * s, r.2 * 0.55, 22.0 * s, 12.5 * s, true, 0, true, false, color);
}
/// A pill button; `right` is its right edge, `cy` its centre line. Returns its rect.
#[allow(clippy::too_many_arguments)]
fn button(g: &mut Gfx, hits: &mut Hits, right: f32, cy: f32, w: f32, h: f32, s: f32, text: &str, fill: u32, hit: Hit) -> R {
    let r = (right - w, cy - h / 2.0, w, h);
    g.fill_round(r.0, r.1, r.2, r.3, h / 2.0, fill);
    g.text(text, r.0, r.1, r.2, r.3, 11.0 * s, false, 1, true, false, WHITE);
    hits.add(r, hit);
    r
}
fn cover(g: &mut Gfx, img: &Img, r: R) {
    let k = (r.2 / img.w as f32).max(r.3 / img.h as f32);
    let (w, h) = (img.w as f32 * k, img.h as f32 * k);
    g.clip(r.0 as i32, r.1 as i32, r.2 as i32, r.3 as i32);
    g.image(img, r.0 + (r.2 - w) / 2.0, r.1 + (r.3 - h) / 2.0, w, h, 1.0);
    g.unclip();
}
fn contain(g: &mut Gfx, img: &Img, r: R) {
    let k = (r.2 / img.w as f32).min(r.3 / img.h as f32).min(1.0);
    let (w, h) = (img.w as f32 * k, img.h as f32 * k);
    g.image(img, r.0 + (r.2 - w) / 2.0, r.1 + (r.3 - h) / 2.0, w, h, 1.0);
}

#[derive(Clone, Copy, PartialEq)]
pub enum Kind {
    Shot,
    Record,
    Note,
    Reminders,
    Shelf,
    Downloads,
    Strip,
    Reduce,
    Convert,
}
impl Kind {
    pub const ALL: [Kind; 9] = [Kind::Shot, Kind::Record, Kind::Note, Kind::Reminders, Kind::Shelf, Kind::Downloads, Kind::Strip, Kind::Reduce, Kind::Convert];
    pub fn id(self) -> &'static str {
        ["screenshot", "record", "note", "reminders", "shelf", "downloads", "shotstrip", "image-reducer", "image-converter"][self as usize]
    }
    fn title(self) -> &'static str {
        ["Screenshot", "Screen recording", "Quick Note", "Reminders", "File shelf", "Downloads", "Recent screenshots", "Reduce size", "Convert"][self as usize]
    }
    /// (feature switch, default)
    pub fn gate(self) -> (&'static str, bool) {
        match self {
            Kind::Shot => ("island-screenshot", true),
            Kind::Record => ("island-capture", true),
            Kind::Note => ("island-card-note", true),
            Kind::Reminders => ("island-notes", true),
            Kind::Shelf => ("island-shelf", true),
            Kind::Downloads => ("island-downloads", true),
            Kind::Strip => ("island-shotstrip", true),
            Kind::Reduce => ("island-imgreduce", false),
            Kind::Convert => ("island-imgconvert", false),
        }
    }
}

struct Tile {
    kind: Kind,
    hits: Hits,
    note: notes::Ed,
    images: HashMap<String, Img>,
    seen: String,
}

impl Card for Tile {
    fn id(&self) -> &'static str {
        self.kind.id()
    }
    fn title(&self) -> String {
        self.kind.title().into()
    }
    fn sizes(&self) -> &'static [TileSize] {
        SIZES
    }
    fn draw(&mut self, g: &mut Gfx, r: R, _size: TileSize, ctx: &CardCtx) {
        self.hits.0.clear();
        let s = ctx.s;
        match self.kind {
            Kind::Shot => self.shots(g, r, s),
            Kind::Record => self.record(g, r, s),
            Kind::Note => self.quick(g, r, s),
            Kind::Reminders => self.reminders(g, r, s),
            Kind::Shelf => self.shelf(g, r, s),
            Kind::Downloads => self.downloads(g, r, s),
            Kind::Strip => self.strip(g, r, s),
            Kind::Reduce => self.image_tool(g, r, s, false),
            Kind::Convert => self.image_tool(g, r, s, true),
        }
        self.seen = self.state();
    }
    fn tick(&mut self) -> bool {
        self.state() != self.seen
    }
    fn click(&mut self, x: f32, y: f32, r: R, _size: TileSize) -> bool {
        let Some(hit) = self.hits.at(x, y) else { return false };
        match hit {
            Hit::Shoot(k) => {
                let (d, save) = (shot::delay(), shot::save_to_file());
                super::after_close(Box::new(move || shot::take(k, d, save)));
            }
            Hit::Delay => {
                let now = shot::delay();
                let next = if now == 0 { 3 } else if now < 5 { 5 } else if now < 10 { 10 } else { 0 };
                util::set("capture-delay", &next.to_string());
            }
            Hit::Dest => util::set_on("capture-save", !shot::save_to_file()),
            Hit::Preview(a) => super::preview_action(a),
            Hit::PreviewClose => super::clear_preview(),
            Hit::PreviewOpen => super::preview_action(Action::Open),
            Hit::Record => {
                if shot::recording() {
                    shot::toggle_record();
                } else {
                    super::after_close(Box::new(shot::toggle_record));
                }
            }
            Hit::NoteClear => {
                let mut t: Vec<char> = notes::quick().chars().collect();
                self.note.clear(&mut t);
                notes::set_quick(&t.iter().collect::<String>());
            }
            Hit::NoteCopy => {
                let t = notes::quick();
                if !t.is_empty() && util::copy_text(&t.replace('\n', "\r\n")) {
                    self.note.copied = Some(Instant::now());
                }
            }
            Hit::NoteType => notes::edit(notes::Purpose::Quick),
            Hit::NewReminder => notes::edit(notes::Purpose::NewReminder),
            Hit::RemoveReminder(i) => notes::remove(i),
            Hit::ShelfRemove(p) => files::remove(&p),
            Hit::ShelfClear => files::clear(),
            // no share sheet yet (hook request): show the first file's Copy / Open with row
            Hit::ShelfShare => {
                if let Some(p) = files::paths().first() {
                    popup::show_file(p.into(), true, false);
                }
            }
            Hit::Download(i) => {
                let d = files::DOWNLOADS.lock().unwrap().get(i).cloned();
                if let Some(d) = d {
                    files::open_download(&d);
                }
            }
            Hit::Strip(p) => super::after_close(Box::new(move || popup::show_file(p, false, false))),
            Hit::StripShare(p) => super::after_close(Box::new(move || popup::show_file(p, true, false))),
            Hit::ImgFormat => cycle("img-format", &imaging::FORMATS.map(String::from), &imaging::format()),
            Hit::ImgA4 => util::set_on("img-a4", !imaging::a4()),
            Hit::ImgKb => cycle("img-kb", &imaging::KB_PRESETS.map(|k| k.to_string()), &imaging::target_kb().to_string()),
            Hit::ImgSize => cycle("img-size", &imaging::SIZE_PRESETS.map(String::from), &imaging::pixel_size()),
            Hit::ImgCrop => util::set("img-fit", if imaging::crop() { "fit" } else { "crop" }),
            Hit::ImgPick(convert) => super::after_close(Box::new(move || imaging::pick_files(convert))),
        }
        let _ = r;
        true
    }
}

fn cycle(key: &str, options: &[String], current: &str) {
    let i = options.iter().position(|o| o == current).map(|i| i + 1).unwrap_or(0);
    util::set(key, &options[i % options.len()]);
}

impl Tile {
    /// Changes when the tile must be redrawn.
    fn state(&self) -> String {
        match self.kind {
            Kind::Shot => format!("{}{}", super::preview().is_some(), popup::armed(super::preview_path().as_ref())),
            Kind::Record => format!("{}{}{}", shot::recording(), shot::rec_seconds(), shot::countdown_left()),
            Kind::Note => format!("{}{}", notes::quick(), self.note.copied_now()),
            Kind::Reminders => format!("{:?}{}", notes::items(), util::now_ticks() / (60 * util::SEC)),
            Kind::Shelf => SHELF.with(|s| s.borrow().items.iter().map(|i| format!("{}{}", i.path, i.icon.is_some())).collect()),
            Kind::Downloads => files::DOWNLOADS.lock().unwrap().iter().map(|d| format!("{}{}{}", d.name, d.size, d.done)).collect(),
            Kind::Strip => format!("{:?}{}", files::STRIP.lock().unwrap(), super::thumb_version()),
            Kind::Reduce | Kind::Convert => format!("{}{:?}{:?}", imaging::busy(), imaging::LAST_REDUCE.lock().unwrap(), imaging::LAST_CONVERT.lock().unwrap()),
        }
    }

    fn shots(&mut self, g: &mut Gfx, r: R, s: f32) {
        if let Some(p) = super::preview() {
            return self.preview(g, r, s, p);
        }
        let w = (r.2 - 24.0 * s) / 4.0;
        let (d, y) = (34.0 * s, r.1 + 5.0 * s);
        for (i, (kind, name)) in [(ShotKind::Full, "Screen"), (ShotKind::Monitor, "Display"), (ShotKind::Region, "Region"), (ShotKind::Window, "Window")].into_iter().enumerate() {
            let x = r.0 + 12.0 * s + i as f32 * w;
            let (cx, cy) = (x + w / 2.0, y + 4.0 * s + d / 2.0);
            g.fill_circle(cx, cy, d / 2.0, argb(40, 255, 255, 255));
            shot_glyph(g, i, cx, cy, 0.9 * s);
            g.text(name, x - 4.0, y + d + 7.0 * s, w + 8.0, 17.0 * s, 11.0 * s, false, 1, true, false, GRAY);
            self.hits.add((x, y, w, 58.0 * s), Hit::Shoot(kind));
        }
        // delay, destination and the last area again
        let cw = (112.0 * s).min((r.2 - 40.0 * s) / 3.0);
        let (ch, top) = (22.0 * s, r.1 + r.3 - 26.0 * s);
        let first = r.0 + (r.2 - 3.0 * cw - 16.0 * s) / 2.0;
        let (delay, save) = (shot::delay(), shot::save_to_file());
        let chips = [
            (if delay == 0 { "No delay".to_string() } else { format!("Delay {} s", delay) }, delay != 0, Hit::Delay),
            (if save { "Save file" } else { "Clipboard only" }.to_string(), !save, Hit::Dest),
            ("Repeat area".to_string(), false, Hit::Shoot(ShotKind::Repeat)),
        ];
        for (i, (t, lit, hit)) in chips.into_iter().enumerate() {
            button(g, &mut self.hits, first + i as f32 * (cw + 8.0 * s) + cw, top + ch / 2.0, cw, ch, s, &t, if lit { BLUE } else { BTN }, hit);
        }
    }

    fn preview(&mut self, g: &mut Gfx, r: R, s: f32, p: super::Preview) {
        let max_w = 100.0 * s;
        if !self.images.contains_key("preview") || self.seen.is_empty() || p.fresh {
            if let Some(img) = popup::fit_pixels(&popup::pic_pixels(&p.image), (240.0 * s) as i32, (240.0 * s * p.image.h as f32 / p.image.w as f32).clamp(1.0, 140.0 * s) as i32) {
                self.images.insert("preview".into(), img);
                super::preview_drawn();
            }
        }
        if let Some(img) = self.images.get("preview") {
            contain(g, img, (r.0 + 8.0 * s, r.1 + 5.0 * s, max_w, r.3 - 10.0 * s));
        }
        self.hits.add((r.0, r.1, max_w + 12.0 * s, r.3), Hit::PreviewOpen);
        let tx = r.0 + max_w + 16.0 * s;
        let saved = p.path.is_some();
        g.text(if saved { "Saved and copied" } else { "Copied to clipboard" }, tx, r.1 + 5.0 * s, r.0 + r.2 - 32.0 * s - tx, 22.0 * s, 13.0 * s, false, 0, true, false, WHITE);
        let row = popup::row(saved);
        let path = p.path.as_ref();
        let cell = (r.0 + r.2 - 6.0 * s - tx) / row.len() as f32;
        let top = r.1 + 30.0 * s;
        let h = r.1 + r.3 - 5.0 * s - top;
        for (i, &a) in row.iter().enumerate() {
            let b = (tx + i as f32 * cell, top, cell - 3.0 * s, h);
            g.fill_round(b.0, b.1, b.2, b.3, 8.0 * s, popup::plate(a, path, false));
            let ink = popup::ink(a, path);
            popup::glyph(g, a, b.0 + b.2 / 2.0, b.1 + b.3 * 0.34, 0.85 * s, ink);
            g.text(popup::label(a, path), b.0, b.1 + b.3 * 0.56, b.2, b.3 * 0.4, 10.5 * s, false, 1, true, false, ink);
            self.hits.add(b, Hit::Preview(a));
        }
        let x = (r.0 + r.2 - 28.0 * s, r.1 + 6.0 * s, 22.0 * s, 22.0 * s);
        let k = 7.0 * s;
        g.line(x.0 + k, x.1 + k, x.0 + x.2 - k, x.1 + x.3 - k, 1.5 * s, GRAY);
        g.line(x.0 + x.2 - k, x.1 + k, x.0 + k, x.1 + x.3 - k, 1.5 * s, GRAY);
        self.hits.add(x, Hit::PreviewClose);
    }

    fn record(&mut self, g: &mut Gfx, r: R, s: f32) {
        let on = shot::recording();
        let left = shot::countdown_left();
        header(g, r, s, "Screen recording", 0xFFFF453A);
        let line = if on {
            let t = shot::rec_seconds();
            format!("{}:{:02}", t / 60, t % 60)
        } else if left > 0 {
            format!("Screenshot in {} s", left)
        } else {
            "Ready".into()
        };
        g.text(&line, r.0 + 18.0 * s, r.1 + 34.0 * s, r.2 * 0.6, 30.0 * s, 22.0 * s, true, 0, true, false, WHITE);
        let how = if shot::find_ffmpeg().is_some() { "ffmpeg" } else { "Xbox Game Bar" };
        g.text(how, r.0 + 18.0 * s, r.1 + r.3 - 28.0 * s, r.2 * 0.6, 18.0 * s, 11.0 * s, false, 0, true, false, GRAY);
        button(g, &mut self.hits, r.0 + r.2 - 18.0 * s, r.1 + r.3 / 2.0 + 6.0 * s, 78.0 * s, 30.0 * s, s, if on { "Stop" } else { "Record" }, if on { 0xFFFF453A } else { BTN }, Hit::Record);
    }

    fn quick(&mut self, g: &mut Gfx, r: R, s: f32) {
        header(g, r, s, "Quick Note", notes::YELLOW);
        let right = r.0 + r.2 - 18.0 * s;
        let boxr = (r.0 + 18.0 * s, r.1 + 32.0 * s, r.2 - 36.0 * s, r.3 - 34.0 * s);
        self.hits.add((boxr.0 - 4.0, boxr.1, boxr.2 + 8.0, boxr.3), Hit::NoteType);
        let undo = self.note.undo.is_some();
        button(g, &mut self.hits, right, r.1 + 17.0 * s, 56.0 * s, 24.0 * s, s, if undo { "Undo" } else { "Clear" }, BTN, Hit::NoteClear);
        let copied = self.note.copied_now();
        button(g, &mut self.hits, right - 62.0 * s, r.1 + 17.0 * s, 56.0 * s, 24.0 * s, s, if copied { "Copied" } else { "Copy" }, BTN, Hit::NoteCopy);
        let text: Vec<char> = notes::quick().chars().collect();
        self.note.draw(g, &text, boxr, s, false, false, WHITE, GRAY);
    }

    fn reminders(&mut self, g: &mut Gfx, r: R, s: f32) {
        header(g, r, s, "Reminders", notes::YELLOW);
        button(g, &mut self.hits, r.0 + r.2 - 18.0 * s, r.1 + 17.0 * s, 56.0 * s, 24.0 * s, s, "New", BTN, Hit::NewReminder);
        let now = util::now_ticks();
        let mut order: Vec<(usize, notes::Note)> = notes::items().into_iter().enumerate().collect();
        // upcoming reminders first (soonest first), then the newest notes
        order.sort_by_key(|(i, n)| if n.due > now { (0, n.due, *i) } else { (1, 0, *i) });
        if order.is_empty() {
            g.text("No notes or reminders", r.0 + 18.0 * s, r.1 + 34.0 * s, r.2 - 36.0 * s, 22.0 * s, 13.0 * s, false, 0, true, false, GRAY);
        }
        let rows = (((r.3 - 34.0 * s) / (20.0 * s)) as usize).max(1);
        for (k, (i, n)) in order.into_iter().take(rows).enumerate() {
            let y = r.1 + 31.0 * s + k as f32 * 20.0 * s;
            g.fill_circle(r.0 + 25.0 * s, y + 10.0 * s, 3.0 * s, notes::YELLOW);
            g.text(&n.text, r.0 + 36.0 * s, y, r.2 - 190.0 * s, 20.0 * s, 13.0 * s, false, 0, true, false, WHITE);
            g.text(&n.when(), r.0 + r.2 - 160.0 * s, y, 118.0 * s, 20.0 * s, 11.0 * s, false, 2, true, false, GRAY);
            self.hits.add((r.0 + 14.0 * s, y, r.2 - 50.0 * s, 20.0 * s), Hit::NewReminder);
            g.text("×", r.0 + r.2 - 36.0 * s, y, 20.0 * s, 20.0 * s, 14.0 * s, false, 1, true, false, GRAY);
            self.hits.add((r.0 + r.2 - 36.0 * s, y, 20.0 * s, 20.0 * s), Hit::RemoveReminder(i));
        }
    }

    fn shelf(&mut self, g: &mut Gfx, r: R, s: f32) {
        SHELF.with(|sh| {
            let mut sh = sh.borrow_mut();
            if let Some(drag) = sh.drag.clone() {
                // drop zone and action tiles
                let ids = files::actions_for(&drag);
                let zone_h = if ids.is_empty() { r.3 - 12.0 * s } else { r.3 - 62.0 * s };
                g.fill_round(r.0 + 12.0 * s, r.1 + 6.0 * s, r.2 - 24.0 * s, zone_h, 16.0 * s, argb(40, 10, 132, 255));
                g.stroke_round(r.0 + 12.0 * s, r.1 + 6.0 * s, r.2 - 24.0 * s, zone_h, 16.0 * s, 2.0, BLUE);
                g.text("Drop to add", r.0 + 12.0 * s, r.1 + 6.0 * s, r.2 - 24.0 * s, zone_h, 13.0 * s, false, 1, true, false, WHITE);
                for (slot, &i) in ids.iter().enumerate() {
                    let t = action_rect(r, s, slot, ids.len());
                    let hot = sh.over == Some(i);
                    g.fill_round(t.0, t.1, t.2, t.3, 14.0 * s, if hot { BLUE } else { argb(40, 255, 255, 255) });
                    g.text(files::ACTIONS[i], t.0, t.1, t.2, t.3, 11.0 * s, false, 1, true, false, WHITE);
                }
                return;
            }
            if sh.items.is_empty() {
                g.text("Drag files here", r.0, r.1, r.2, r.3, 13.0 * s, false, 1, true, false, GRAY);
                return;
            }
            const COLS: usize = 5;
            let rows_shown = (((r.3 - 30.0 * s) / (62.0 * s)) as usize).clamp(1, 2);
            let rows = sh.items.len().div_ceil(COLS);
            sh.scroll = sh.scroll.min(rows.saturating_sub(rows_shown));
            let tw = (r.2 - 24.0 * s) / COLS as f32;
            let icon = 34.0 * s;
            let from = sh.scroll * COLS;
            for (cell, item) in sh.items.iter().skip(from).take(rows_shown * COLS).enumerate() {
                let t = (r.0 + 12.0 * s + (cell % COLS) as f32 * tw, r.1 + 3.0 * s + (cell / COLS) as f32 * 62.0 * s, tw, 62.0 * s);
                if let Some(i) = &item.icon {
                    contain(g, i, (t.0 + (t.2 - icon) / 2.0, t.1 + 5.0 * s, icon, icon));
                }
                g.text(&item.name, t.0 + 4.0 * s, t.1 + 42.0 * s, t.2 - 8.0 * s, 18.0 * s, 10.5 * s, false, 1, true, false, WHITE);
                let d = 15.0 * s;
                let x = (t.0 + t.2 - d - 3.0 * s, t.1 + 2.0 * s, d, d);
                g.fill_circle(x.0 + d / 2.0, x.1 + d / 2.0, d / 2.0, argb(255, 110, 110, 116));
                g.line(x.0 + d * 0.32, x.1 + d * 0.32, x.0 + d * 0.68, x.1 + d * 0.68, 1.4 * s, WHITE);
                g.line(x.0 + d * 0.68, x.1 + d * 0.32, x.0 + d * 0.32, x.1 + d * 0.68, 1.4 * s, WHITE);
                self.hits.add(x, Hit::ShelfRemove(item.path.clone()));
            }
            let fy = r.1 + r.3 - 15.0 * s;
            let mut count = if sh.items.len() == 1 { "1 file".to_string() } else { format!("{} files", sh.items.len()) };
            if rows > rows_shown {
                count += "  ·  scroll";
            }
            g.text(&count, r.0 + 22.0 * s, fy - 11.0 * s, 150.0 * s, 22.0 * s, 11.0 * s, false, 0, true, false, GRAY);
            let right = r.0 + r.2 - 14.0 * s;
            button(g, &mut self.hits, right, fy, 76.0 * s, 22.0 * s, s, "Clear all", BTN, Hit::ShelfClear);
            if util::on("island-share", true) {
                button(g, &mut self.hits, right - 84.0 * s, fy, 62.0 * s, 22.0 * s, s, "Share", BTN, Hit::ShelfShare);
            }
        });
    }

    fn downloads(&mut self, g: &mut Gfx, r: R, s: f32) {
        let list = files::DOWNLOADS.lock().unwrap().clone();
        if list.is_empty() {
            header(g, r, s, "Downloads", BLUE);
            g.text("No downloads right now", r.0 + 18.0 * s, r.1 + 34.0 * s, r.2 - 36.0 * s, 22.0 * s, 13.0 * s, false, 0, true, false, GRAY);
            return;
        }
        let rows = ((r.3 / (46.0 * s)) as usize).max(1);
        let h = r.3 / rows.min(list.len()).max(1) as f32;
        for (i, d) in list.iter().take(rows).enumerate() {
            let (top, size) = (r.1 + i as f32 * h, 24.0 * s);
            let (x, cy) = (r.0 + 20.0 * s, top + h / 2.0);
            let c = if d.done { 0xFF30D158 } else { BLUE };
            if d.done {
                g.stroke_circle(x + size / 2.0, cy, size / 2.0, 2.4 * s, c);
                g.polyline(&[(x + 7.0 * s, cy), (x + 11.0 * s, cy + 4.0 * s), (x + 18.0 * s, cy - 4.0 * s)], 2.0 * s, WHITE);
            } else {
                // the total size isn't known, so the ring spins
                let turn = (unsafe { windows::Win32::System::SystemInformation::GetTickCount64() } % 1200) as f32 / 1200.0 * 360.0;
                g.stroke_circle(x + size / 2.0, cy, size / 2.0, 2.4 * s, argb(50, 255, 255, 255));
                g.arc(x + size / 2.0, cy, size / 2.0, turn, 100.0, 2.4 * s, c);
                g.polyline(&[(x + 12.0 * s, cy - 5.0 * s), (x + 12.0 * s, cy + 5.0 * s)], 1.8 * s, WHITE);
                g.polyline(&[(x + 8.0 * s, cy + 1.0 * s), (x + 12.0 * s, cy + 5.0 * s), (x + 16.0 * s, cy + 1.0 * s)], 1.8 * s, WHITE);
            }
            let tx = x + size + 12.0 * s;
            let tw = r.0 + r.2 - 22.0 * s - tx;
            let sub = if d.done {
                format!("{}  ·  Click to open", files::bytes(d.size))
            } else if d.speed > 0 {
                format!("{}  ·  {}/s", files::bytes(d.size), files::bytes(d.speed))
            } else {
                files::bytes(d.size)
            };
            g.text(&d.name, tx, cy - 19.0 * s, tw, 20.0 * s, 13.0 * s, false, 0, true, false, WHITE);
            g.text(&sub, tx, cy + 1.0 * s, tw, 18.0 * s, 11.0 * s, false, 0, true, false, GRAY);
            self.hits.add((r.0 + 10.0 * s, top, r.2 - 20.0 * s, h), Hit::Download(i));
        }
    }

    fn strip(&mut self, g: &mut Gfx, r: R, s: f32) {
        let shots: Vec<(PathBuf, SystemTime)> = files::STRIP.lock().unwrap().clone();
        header(g, r, s, "Recent screenshots", BLUE);
        if util::on("island-share", true) {
            if let Some(f) = shots.first() {
                button(g, &mut self.hits, r.0 + r.2 - 18.0 * s, r.1 + 15.0 * s, 62.0 * s, 20.0 * s, s, "Share", BTN, Hit::StripShare(f.0.clone()));
            }
        }
        let gap = 8.0 * s;
        let w = (r.2 - 36.0 * s - 3.0 * gap) / 4.0;
        let (h, y) = ((r.3 - 38.0 * s).max(20.0), r.1 + 30.0 * s);
        for (i, (p, _)) in shots.iter().take(4).enumerate() {
            let b = (r.0 + 18.0 * s + i as f32 * (w + gap), y, w, h);
            g.fill_round(b.0, b.1, b.2, b.3, 8.0 * s, argb(40, 255, 255, 255));
            if let Some(px) = super::strip_thumb(&p.to_string_lossy()) {
                if let Some(img) = Img::from_pixels(px) {
                    cover(g, &img, b);
                }
            }
            self.hits.add(b, Hit::Strip(p.clone()));
        }
        if shots.is_empty() {
            g.text("No screenshots yet", r.0 + 18.0 * s, y, r.2 - 36.0 * s, 22.0 * s, 13.0 * s, false, 0, true, false, GRAY);
        }
    }

    fn image_tool(&mut self, g: &mut Gfx, r: R, s: f32, convert: bool) {
        header(g, r, s, if convert { "Convert" } else { "Reduce size" }, 0xFF64D2FF);
        let mut chips: Vec<(String, Hit)> = vec![]; // left to right
        if convert {
            let f = imaging::format();
            chips.push((format!("To {}", f.to_uppercase()), Hit::ImgFormat));
            if f == "pdf" {
                chips.push((if imaging::a4() { "A4" } else { "As is" }.into(), Hit::ImgA4));
            }
        } else {
            let size = imaging::pixel_size();
            chips.push((format!("{} KB", imaging::target_kb()), Hit::ImgKb));
            chips.push((imaging::size_label(&size), Hit::ImgSize));
            if size != "keep" {
                chips.push((if imaging::crop() { "Crop" } else { "Fit" }.into(), Hit::ImgCrop));
            }
        }
        chips.push(("Pick…".into(), Hit::ImgPick(convert)));
        // The row fills the card's side padding exactly: even gaps, the same room round every label.
        let n = chips.len() as f32;
        let (gap, left) = (6.0 * s, r.0 + 18.0 * s);
        let mut x = r.0 + r.2 - 18.0 * s;
        let room = x - left - gap * (n - 1.0);
        let widths: Vec<f32> = chips.iter().map(|c| g.measure(&c.0, 11.0 * s, false)).collect();
        let text: f32 = widths.iter().sum();
        let pad = (room - text) / n;
        for (i, (t, hit)) in chips.into_iter().enumerate().rev() {
            let cw = if pad >= 0.0 { widths[i] + pad } else { widths[i] * room / text };
            button(g, &mut self.hits, x, r.1 + 45.0 * s, cw, 24.0 * s, s, &t, BTN, hit);
            x -= cw + gap;
        }
        let last = if convert { imaging::LAST_CONVERT.lock().unwrap().clone() } else { imaging::LAST_REDUCE.lock().unwrap().clone() };
        let notice = if convert || imaging::busy() { None } else { imaging::LAST_NOTICE.lock().unwrap().clone() };
        let (line, ink) = if imaging::busy() {
            ("Working…".to_string(), GRAY)
        } else if let Some(n) = notice {
            (format!("{} · {}", n, last.unwrap_or_default()), 0xFFFF9F0A)
        } else {
            (last.unwrap_or_else(|| "Drop images or PDFs here".into()), GRAY)
        };
        g.text(&line, r.0 + 12.0 * s, r.1 + r.3 - 28.0 * s, r.2 - 24.0 * s, 20.0 * s, 11.0 * s, false, 1, true, false, ink);
    }
}

/// Drop-action tile `slot` of `n` inside the shelf tile.
pub fn action_rect(r: R, s: f32, slot: usize, n: usize) -> R {
    let gap = 8.0 * s;
    let w = (r.2 - 24.0 * s - (n as f32 - 1.0) * gap) / n as f32;
    (r.0 + 12.0 * s + slot as f32 * (w + gap), r.1 + r.3 - 52.0 * s, w, 46.0 * s)
}

/// Screen, display, region and window glyphs on a 20-unit grid.
fn shot_glyph(g: &mut Gfx, i: usize, cx: f32, cy: f32, s: f32) {
    let w = 1.6 * s;
    match i {
        0 => {
            g.stroke_round(cx - 8.0 * s, cy - 6.0 * s, 16.0 * s, 12.0 * s, 3.0 * s, w, WHITE);
            g.fill_circle(cx, cy, 3.0 * s, WHITE);
        }
        1 => {
            g.stroke_round(cx - 8.0 * s, cy - 7.0 * s, 16.0 * s, 11.0 * s, 2.0 * s, w, WHITE);
            g.line(cx - 4.0 * s, cy + 8.0 * s, cx + 4.0 * s, cy + 8.0 * s, w, WHITE);
            g.line(cx, cy + 4.0 * s, cx, cy + 8.0 * s, w, WHITE);
        }
        2 => {
            for (sx, sy) in [(-1.0f32, -1.0f32), (1.0, -1.0), (-1.0, 1.0), (1.0, 1.0)] {
                g.polyline(&[(cx + sx * 8.0 * s, cy + sy * 3.0 * s), (cx + sx * 8.0 * s, cy + sy * 7.0 * s), (cx + sx * 4.0 * s, cy + sy * 7.0 * s)], w, WHITE);
            }
        }
        _ => {
            g.stroke_round(cx - 8.0 * s, cy - 7.0 * s, 16.0 * s, 14.0 * s, 2.5 * s, w, WHITE);
            g.line(cx - 8.0 * s, cy - 3.0 * s, cx + 8.0 * s, cy - 3.0 * s, w, WHITE);
        }
    }
}

pub fn all() -> Vec<Box<dyn Card>> {
    Kind::ALL.into_iter().map(|kind| Box::new(Tile { kind, hits: Hits::default(), note: Default::default(), images: HashMap::new(), seen: String::new() }) as Box<dyn Card>).collect()
}
