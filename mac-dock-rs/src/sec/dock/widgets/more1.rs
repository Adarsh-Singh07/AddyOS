//! C# WidgetsMore.cs: Focus Timer, Task List, Quick Note, Dice and Coin, Password Generator, Color Picker,
//! Drives and Trash, Photo Frame.
use super::model::*;
use super::os;
use super::paint::Tile;
use crate::gfx::{Img, Pixels};
use std::collections::HashMap;
use std::rc::Rc;
use std::sync::{Arc, Mutex};

#[link(name = "bcrypt")]
extern "system" {
    fn BCryptGenRandom(alg: isize, buf: *mut u8, len: u32, flags: u32) -> i32;
}
/// Unbiased random number in 0..n (n <= 256 uses one byte).
pub fn random(n: u32) -> u32 {
    let limit = u32::MAX - u32::MAX % n.max(1);
    loop {
        let mut b = [0u8; 4];
        if unsafe { BCryptGenRandom(0, b.as_mut_ptr(), 4, 2) } != 0 {
            return 0;
        }
        let v = u32::from_le_bytes(b);
        if v < limit {
            return v % n.max(1);
        }
    }
}

// ===================================================================== Focus timer
const WORK: i32 = 25 * 60;
const REST: i32 = 5 * 60;
pub struct Focus {
    running: bool,
    rest: bool,
    left: i32,
    ends: f64,
}
impl Default for Focus {
    fn default() -> Self {
        Focus { running: false, rest: false, left: WORK, ends: 0.0 }
    }
}
impl Focus {
    fn length(&self) -> i32 {
        if self.rest {
            REST
        } else {
            WORK
        }
    }
    fn left(&self) -> i32 {
        if self.running {
            (self.ends - os::unix()).ceil().max(0.0) as i32
        } else {
            self.left
        }
    }
}
impl Widget for Focus {
    fn meta(&self) -> &'static Meta {
        meta!("focus", "Focus Timer", "Productivity", false, "Pomodoro: 25 minutes of focus, 5 minute break, with a soft beep at the end.")
    }
    fn tick(&mut self, _cx: &mut Cx) {
        if !self.running || self.left() > 0 {
            return;
        }
        self.running = false;
        self.rest = !self.rest;
        self.left = self.length();
        os::asterisk();
    }
    fn sig(&mut self) -> String {
        format!("{}|{}|{}|{}", self.running, self.rest, self.left() / 10, (self.left() + 59) / 60)
    }
    fn draw(&mut self, t: &mut Tile) {
        t.plate(rgb(0x2C2C32), rgb(0x18181C));
        let s = t.s;
        let (c, rad, wd) = (s * 0.5, s * 0.35, s * 0.08);
        t.g.stroke_circle(c, c, rad, wd, 0x32FFFFFF);
        let sweep = (360.0 * self.left() as f32 / self.length() as f32).clamp(1.0, 359.99);
        t.g.arc(c, c, rad, -90.0, sweep, wd, if self.rest { GREEN } else { RED });
        t.mid(&((self.left() + 59) / 60).to_string(), s * 0.27, true, if self.running { WHITE } else { SOFT }, 0.0, s);
    }
    fn rows(&mut self, cx: &mut Cx) -> Vec<Row> {
        self.tick(cx);
        let l = self.left();
        vec![
            Row::title("Focus Timer"),
            Row::big(format!("{:02}:{:02}", l / 60, l % 60), format!("{}{}", if self.rest { "Break" } else { "Focus" }, if self.running { "" } else { " - paused" })),
            Row::buttons([(if self.running { "Pause" } else { "Start" }, 1), ("Reset", 2)]),
        ]
    }
    fn act(&mut self, id: u32, _cx: &mut Cx) {
        if id == 1 {
            if self.running {
                self.left = self.left();
                self.running = false;
            } else {
                self.ends = os::unix() + self.left as f64;
                self.running = true;
            }
        } else {
            *self = Focus::default();
        }
    }
}

// ===================================================================== Task list
#[derive(Default)]
pub struct Tasks {
    list: Option<Vec<(bool, String)>>,
}
impl Tasks {
    /// Not cached after a failed read, so the file is never saved over with nothing.
    fn items(&mut self) -> &[(bool, String)] {
        if self.list.is_none() {
            self.list = os::read_data("widget-tasks.txt").map(|lines| {
                lines
                    .iter()
                    .filter(|l| l.len() > 2 && l.as_bytes()[1] == b'|')
                    .map(|l| (l.as_bytes()[0] == b'1', l[2..].to_string()))
                    .collect()
            });
        }
        self.list.as_deref().unwrap_or(&[])
    }
    fn save(&self) {
        if let Some(l) = &self.list {
            os::write_data("widget-tasks.txt", &l.iter().map(|j| format!("{}|{}", u8::from(j.0), j.1)).collect::<Vec<_>>());
        }
    }
    fn open(&mut self) -> usize {
        self.items().iter().filter(|j| !j.0).count()
    }
}
impl Widget for Tasks {
    fn meta(&self) -> &'static Meta {
        meta!("tasks", "Task List", "Productivity", false, "A small local to-do list. Click a task to mark it done.")
    }
    fn sig(&mut self) -> String {
        self.open().to_string()
    }
    fn draw(&mut self, t: &mut Tile) {
        t.plate(rgb(0xFEFEFF), rgb(0xE8E8EE));
        let s = t.s;
        let n = self.open();
        t.mid(&n.to_string(), s * 0.42, true, BLUE, s * 0.08, s * 0.58);
        t.mid(if n == 1 { "task" } else { "tasks" }, s * 0.15, false, rgb(0x5A5A60), s * 0.64, s * 0.24);
    }
    fn rows(&mut self, _cx: &mut Cx) -> Vec<Row> {
        let mut l = vec![Row::title(format!("Tasks - {} open", self.open()))];
        let all = self.items();
        if all.is_empty() {
            l.push(Row::line("Nothing to do", ""));
        }
        let mut order: Vec<usize> = (0..all.len()).collect();
        order.sort_by_key(|&i| all[i].0);
        for &i in order.iter().take(10) {
            let (done, text) = &all[i];
            let label = format!("{}{}", if *done { "Done: " } else { "" }, os::clean(text));
            l.push(Row::buttons([(label, 10 + i as u32)]).lit(&[*done]).color(rgb(0x288C46)));
        }
        if all.len() > 10 {
            l.push(Row::line(format!("+ {} more", all.len() - 10), ""));
        }
        l.push(Row::gap());
        l.push(Row::buttons([("Add", 1), ("Clear done", 2)]));
        l
    }
    fn act(&mut self, id: u32, cx: &mut Cx) {
        self.items();
        match id {
            1 => cx.prompt(1, "New task", ""),
            2 => {
                if let Some(l) = self.list.as_mut() {
                    l.retain(|j| !j.0);
                }
                self.save();
            }
            _ => {
                if let Some(j) = self.list.as_mut().and_then(|l| l.get_mut(id.wrapping_sub(10) as usize)) {
                    j.0 = !j.0;
                }
                self.save();
            }
        }
    }
    fn prompted(&mut self, _id: u32, text: String, _cx: &mut Cx) {
        self.items();
        if text.trim().is_empty() {
            return;
        }
        if let Some(l) = self.list.as_mut() {
            l.push((false, text.trim().to_string()));
        }
        self.save();
    }
}

// ===================================================================== Quick note (widget-note.txt, shared with the island card)
#[derive(Default)]
pub struct Note {
    cache: (Option<std::time::SystemTime>, String),
}
impl Note {
    fn text(&mut self) -> &str {
        let dir = crate::util::data_dir();
        let mut f = dir.join("widget-note.txt");
        // A note left in the earlier Sticky note card carries over when there is no widget note yet.
        if !f.exists() {
            f = dir.join("island-sticky.txt");
        }
        let t = std::fs::metadata(&f).and_then(|m| m.modified()).ok();
        if t != self.cache.0 {
            self.cache = (t, std::fs::read_to_string(&f).map(|s| s.trim_start_matches('\u{feff}').replace("\r\n", "\n")).unwrap_or_default());
        }
        &self.cache.1
    }
}
impl Widget for Note {
    fn meta(&self) -> &'static Meta {
        meta!("note", "Quick Note", "Productivity", false, "One sticky note, saved on this PC, with a copy button.")
    }
    fn sig(&mut self) -> String {
        self.text().to_string()
    }
    fn draw(&mut self, t: &mut Tile) {
        t.plate(rgb(0xFFE878), rgb(0xFACE3C));
        let n = self.text();
        let txt = if n.is_empty() { "Note".to_string() } else { os::clean(&n.chars().take(40).collect::<String>()) };
        let s = t.s;
        t.text_wrap(&txt, s * 0.16, true, rgb(0x46360A), s * 0.09, s * 0.1, s * 0.82, s * 0.8, 0);
    }
    fn rows(&mut self, _cx: &mut Cx) -> Vec<Row> {
        let mut l = vec![Row::title("Quick Note")];
        let mut lines = vec![];
        let mut cur = String::new();
        for word in os::clean(self.text()).split(' ').filter(|w| !w.is_empty()) {
            let mut w: Vec<char> = word.chars().collect();
            if !cur.is_empty() && cur.chars().count() + 1 + w.len() > 34 {
                lines.push(std::mem::take(&mut cur));
            }
            while w.len() > 34 {
                lines.push(w.drain(..34).collect());
            }
            if !cur.is_empty() {
                cur.push(' ');
            }
            cur.extend(w);
        }
        if !cur.is_empty() {
            lines.push(cur);
        }
        if lines.is_empty() {
            lines.push("Empty note".into());
        }
        let more = lines.len() > 10;
        l.extend(lines.into_iter().take(10).map(|s| Row::line(s, "")));
        if more {
            l.push(Row::line("...", ""));
        }
        l.push(Row::gap());
        l.push(Row::buttons([("Edit", 1), ("Copy", 2)]));
        l
    }
    fn act(&mut self, id: u32, cx: &mut Cx) {
        let n = self.text().to_string();
        if id == 1 {
            cx.prompt(1, "Quick note", n);
        } else {
            os::copy(&n);
        }
    }
    fn prompted(&mut self, _id: u32, text: String, _cx: &mut Cx) {
        let p = crate::util::data_dir().join("widget-note.txt");
        let text: String = text.chars().take(2000).collect();
        if let Err(e) = std::fs::write(p, format!("\u{feff}{}", text.replace('\n', "\r\n"))) {
            crate::util::log(&format!("Quick note: {e}"));
        }
        self.cache = (None, String::new());
    }
}

// ===================================================================== Dice and coin
const BALL: [&str; 10] = ["Yes", "No", "Maybe", "For sure", "Ask again", "Not now", "Likely", "Doubtful", "Go for it", "Better not"];
pub struct Dice {
    result: String,
    kind: &'static str,
    until: f64,
}
impl Default for Dice {
    fn default() -> Self {
        Dice { result: "?".into(), kind: "Pick one below", until: 0.0 }
    }
}
impl Dice {
    fn shown(&self) -> String {
        if os::unix() < self.until {
            ["|", "/", "-", "\\"][(os::tick_ms() / 250 % 4) as usize].to_string()
        } else {
            self.result.clone()
        }
    }
}
impl Widget for Dice {
    fn meta(&self) -> &'static Meta {
        meta!("dice", "Dice and Coin", "Media and fun", false, "Roll a d6 or d20, flip a coin or ask the Magic 8-ball.")
    }
    fn sig(&mut self) -> String {
        format!("{}|{}", self.shown(), self.kind)
    }
    fn draw(&mut self, t: &mut Tile) {
        t.plate(rgb(0xAF52DE), rgb(0x6E32AA));
        let s = t.s;
        let v = self.shown();
        let n = v.chars().count();
        let px = s * if n <= 2 { 0.5 } else if n <= 5 { 0.3 } else { 0.18 };
        if n > 5 {
            t.text_wrap(&v, px, true, WHITE, s * 0.06, 0.0, s * 0.88, s, 1);
        } else {
            t.text(&v, px, true, WHITE, s * 0.06, 0.0, s * 0.88, s, 1);
        }
    }
    fn rows(&mut self, _cx: &mut Cx) -> Vec<Row> {
        vec![
            Row::title("Dice and Coin"),
            Row::big(if os::unix() < self.until { "...".to_string() } else { self.result.clone() }, self.kind),
            Row::buttons([("Roll d6", 1), ("Roll d20", 2)]),
            Row::buttons([("Flip coin", 3), ("Magic 8-ball", 4)]),
        ]
    }
    fn act(&mut self, id: u32, _cx: &mut Cx) {
        let (kind, result) = match id {
            1 => ("d6", (random(6) + 1).to_string()),
            2 => ("d20", (random(20) + 1).to_string()),
            3 => ("Coin", if random(2) == 0 { "Heads".into() } else { "Tails".into() }),
            _ => ("Magic 8-ball", BALL[random(10) as usize].to_string()),
        };
        self.kind = kind;
        self.result = result;
        self.until = os::unix() + 1.5;
    }
}

// ===================================================================== Password generator (memory only)
const CHARS: &[u8] = b"ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%^&*-_=+?";
pub struct Password {
    length: usize,
    value: String,
}
impl Default for Password {
    fn default() -> Self {
        Password { length: 16, value: String::new() }
    }
}
impl Widget for Password {
    fn meta(&self) -> &'static Meta {
        meta!("password", "Password Generator", "Utilities", false, "Strong random passwords of 12, 16 or 24 characters. Never saved to disk.")
    }
    fn draw(&mut self, t: &mut Tile) {
        t.plate(rgb(0x34A078), rgb(0x18644C));
        let s = t.s;
        t.mid("***", s * 0.34, true, WHITE, s * 0.18, s * 0.5);
        t.mid("PASS", s * 0.15, true, SOFT, s * 0.62, s * 0.24);
    }
    fn rows(&mut self, _cx: &mut Cx) -> Vec<Row> {
        vec![
            Row::title("Password Generator"),
            Row::title(if self.value.is_empty() { "Press Generate".to_string() } else { self.value.clone() }),
            Row::buttons([("12", 12), ("16", 16), ("24", 24)]).lit(&[self.length == 12, self.length == 16, self.length == 24]),
            Row::buttons([("Generate", 1), ("Copy", 2)]),
        ]
    }
    fn act(&mut self, id: u32, _cx: &mut Cx) {
        match id {
            2 => return os::copy(&self.value),
            1 => {}
            n => self.length = n as usize,
        }
        self.value = (0..self.length).map(|_| CHARS[random(CHARS.len() as u32) as usize] as char).collect();
    }
}

// ===================================================================== Color picker
pub struct ColorPick {
    picked: u32,
    at: f64,
}
impl Default for ColorPick {
    fn default() -> Self {
        ColorPick { picked: BLUE, at: 0.0 }
    }
}
impl ColorPick {
    fn wait(&self) -> i32 {
        if self.at == 0.0 {
            0
        } else {
            (self.at - os::unix()).ceil().max(1.0) as i32
        }
    }
    fn hex(&self) -> String {
        format!("#{:06X}", self.picked & 0xFFFFFF)
    }
}
impl Widget for ColorPick {
    fn meta(&self) -> &'static Meta {
        meta!("color", "Color Picker", "Utilities", false, "Point at anything: after 3 seconds the color under the cursor is picked, with HEX and RGB.")
    }
    fn sig(&mut self) -> String {
        format!("{}|{}", self.hex(), self.wait())
    }
    fn draw(&mut self, t: &mut Tile) {
        t.plate(rgb(0x46464E), rgb(0x28282E));
        let s = t.s;
        t.g.fill_circle(s / 2.0, s / 2.0, s * 0.3, self.picked);
        t.g.stroke_circle(s / 2.0, s / 2.0, s * 0.3, s * 0.035, WHITE);
        if self.wait() > 0 {
            let (r, g, b) = ((self.picked >> 16) & 255, (self.picked >> 8) & 255, self.picked & 255);
            let light = (r.max(g).max(b) + r.min(g).min(b)) as f32 / 510.0 > 0.6;
            t.mid(&self.wait().to_string(), s * 0.34, true, if light { 0xFF000000 } else { WHITE }, 0.0, s);
        }
    }
    fn rows(&mut self, _cx: &mut Cx) -> Vec<Row> {
        let c = self.picked;
        vec![
            Row::title("Color Picker"),
            Row::big(self.hex(), format!("RGB {}, {}, {}", (c >> 16) & 255, (c >> 8) & 255, c & 255)),
            Row::bar("Swatch", "", 1.0, c),
            Row::buttons([("Pick in 3 s", 1), ("Copy HEX", 2)]),
        ]
    }
    fn act(&mut self, id: u32, cx: &mut Cx) {
        match id {
            1 if self.at == 0.0 => {
                self.at = os::unix() + 3.0;
                cx.close();
                cx.later(3000, 3);
            }
            2 => os::copy(&self.hex()),
            3 => {
                use windows::Win32::Graphics::Gdi::{GetDC, GetPixel, ReleaseDC};
                self.at = 0.0;
                let p = crate::sys::cursor_pos();
                unsafe {
                    let dc = GetDC(None);
                    let c = GetPixel(dc, p.x, p.y).0;
                    ReleaseDC(None, dc);
                    if c != 0xFFFF_FFFF {
                        self.picked = 0xFF00_0000 | ((c & 255) << 16) | (c & 0xFF00) | ((c >> 16) & 255);
                    }
                }
                os::asterisk();
            }
            _ => {}
        }
    }
    fn removed(&mut self) {
        self.at = 0.0;
    }
}

// ===================================================================== Drives and Recycle Bin
#[derive(Clone)]
struct Drive {
    name: String,
    total: u64,
    free: u64,
}
impl Drive {
    fn used(&self) -> f32 {
        if self.total > 0 {
            1.0 - self.free as f32 / self.total as f32
        } else {
            0.0
        }
    }
}
#[derive(Default)]
pub struct Drives {
    shared: Arc<Mutex<(Vec<Drive>, bool)>>,
    read_at: f64,
}
impl Drives {
    fn list(&self) -> Vec<Drive> {
        self.shared.lock().map(|s| s.0.clone()).unwrap_or_default()
    }
}
fn size_text(b: u64) -> String {
    if b < 1073741824 {
        format!("{:.0} MB", b as f64 / 1048576.0)
    } else {
        format!("{:.0} GB", b as f64 / 1073741824.0)
    }
}
impl Widget for Drives {
    fn meta(&self) -> &'static Meta {
        meta!("drives", "Drives and Trash", "System", false, "Free space on each fixed drive, with Open and Empty Recycle Bin buttons.")
    }
    fn tick(&mut self, _cx: &mut Cx) {
        let busy = self.shared.lock().map(|s| s.1).unwrap_or(true);
        if busy || os::unix() - self.read_at < 15.0 {
            return;
        }
        self.read_at = os::unix();
        let out = self.shared.clone();
        if let Ok(mut s) = out.lock() {
            s.1 = true;
        }
        std::thread::spawn(move || {
            use windows::Win32::Storage::FileSystem::{GetDriveTypeW, GetLogicalDrives};
            let mask = unsafe { GetLogicalDrives() };
            let mut l = vec![];
            for i in 0..26u8 {
                if mask & (1 << i) == 0 {
                    continue;
                }
                let name = format!("{}:", (b'A' + i) as char);
                let root = crate::util::wide(&format!("{name}\\"));
                if unsafe { GetDriveTypeW(crate::util::pw(&root)) } != 3 {
                    continue; // fixed drives only
                }
                if let Some((total, free)) = super::basic::disk_space(&format!("{name}\\")) {
                    l.push(Drive { name, total, free });
                }
            }
            if let Ok(mut s) = out.lock() {
                *s = (l, false);
            }
        });
    }
    fn sig(&mut self) -> String {
        self.list().iter().map(|d| format!("{}{}", d.name, (d.used() * 50.0) as i32)).collect::<Vec<_>>().join("|")
    }
    fn draw(&mut self, t: &mut Tile) {
        t.plate(rgb(0x2C2C32), rgb(0x18181C));
        let s = t.s;
        let all = self.list();
        let n = all.len().min(3);
        if n == 0 {
            return t.mid("Drives", s * 0.18, true, SOFT, 0.0, s);
        }
        let (h, top) = (s * 0.8 / n as f32, s * 0.1);
        for (i, d) in all.iter().take(n).enumerate() {
            let y = top + i as f32 * h + (h - s * 0.24) / 2.0;
            t.text(&d.name, s * 0.12, true, SOFT, s * 0.08, y - 2.0, s * 0.84, s * 0.15, 0);
            let (tx, ty, tw, th) = (s * 0.12, y + s * 0.15, s * 0.76, s * 0.08);
            t.g.fill_round(tx, ty, tw, th, th / 2.0, 0x2EFFFFFF);
            t.g.fill_round(tx, ty, (tw * d.used()).max(th), th, th / 2.0, ramp(d.used()));
        }
    }
    fn rows(&mut self, cx: &mut Cx) -> Vec<Row> {
        self.tick(cx);
        let mut l = vec![Row::title("Drives")];
        l.extend(self.list().iter().take(8).map(|d| Row::bar(d.name.clone(), format!("{} free of {}", size_text(d.free), size_text(d.total)), d.used(), ramp(d.used()))));
        l.push(Row::gap());
        l.push(Row::buttons([("Open Recycle Bin", 1), ("Empty", 2)]));
        l
    }
    fn act(&mut self, id: u32, cx: &mut Cx) {
        if id == 1 {
            return cx.open("shell:RecycleBinFolder");
        }
        cx.close();
        // Windows asks for confirmation; its own thread keeps the dock responsive while it empties.
        cx.run(|| {
            os::spawn_sta(|| unsafe {
                let _ = windows::Win32::UI::Shell::SHEmptyRecycleBinW(None, windows::core::PCWSTR::null(), 0);
            })
        });
    }
}

// ===================================================================== Photo frame
struct Loaded {
    folder: String,
    path: String,
    files: Vec<String>,
    thumb: Option<Pixels>,
}
#[derive(Default)]
pub struct Photo {
    done: Arc<Mutex<Option<Loaded>>>,
    cache: HashMap<String, Rc<Img>>,
    files: Option<Vec<String>>,
    folder: String,
    shown: String,
    current: Option<Rc<Img>>,
    index: i64,
    loading: bool,
    next_at: f64,
    scanned_at: f64,
}
fn photo_folder() -> String {
    let d = os::opt("widget-photo-dir");
    if d.is_empty() {
        os::pictures()
    } else {
        d
    }
}
/// Pictures in a folder; cloud-only files (offline / recall on access) are skipped so nothing gets downloaded.
pub fn scan_pictures(dir: &str, ext: &[&str], max: usize) -> std::io::Result<Vec<String>> {
    use std::os::windows::fs::MetadataExt;
    Ok(std::fs::read_dir(dir)?
        .flatten()
        .filter(|e| {
            let p = e.path();
            let ok = p.extension().map(|x| ext.iter().any(|w| x.eq_ignore_ascii_case(w))).unwrap_or(false);
            ok && e.metadata().map(|m| !m.is_dir() && m.file_attributes() & (0x1000 | 0x400000 | 0x40000) == 0).unwrap_or(false)
        })
        .take(max)
        .map(|e| e.path().to_string_lossy().into_owned())
        .collect())
}
/// EXIF orientation tag of a JPEG (1 when there is none).
fn orientation(path: &str) -> u16 {
    use std::io::Read;
    let mut b = vec![0u8; 128 * 1024];
    let n = std::fs::File::open(path).and_then(|mut f| f.read(&mut b)).unwrap_or(0);
    b.truncate(n);
    let Some(at) = b.windows(6).position(|w| w == b"Exif\0\0") else { return 1 };
    let t = &b[at + 6..];
    if t.len() < 14 {
        return 1;
    }
    let le = t[0] == b'I';
    let u16at = |i: usize| t.get(i..i + 2).map(|v| if le { u16::from_le_bytes([v[0], v[1]]) } else { u16::from_be_bytes([v[0], v[1]]) }).unwrap_or(0);
    let u32at = |i: usize| t.get(i..i + 4).map(|v| if le { u32::from_le_bytes([v[0], v[1], v[2], v[3]]) } else { u32::from_be_bytes([v[0], v[1], v[2], v[3]]) }).unwrap_or(0);
    let ifd = u32at(4) as usize;
    for i in 0..u16at(ifd) as usize {
        let e = ifd.saturating_add(2 + i * 12);
        if u16at(e) == 0x112 {
            return u16at(e + 8);
        }
    }
    1
}
/// 128 px centre-cropped square, rotated as the camera says.
fn square_thumb(path: &str) -> Option<Pixels> {
    let p = Pixels::from_file(path)?;
    let side = p.w.min(p.h);
    let (ox, oy) = ((p.w - side) / 2, (p.h - side) / 2);
    let mut v = Vec::with_capacity((side * side * 4) as usize);
    for y in 0..side {
        let a = (((oy + y) * p.w + ox) * 4) as usize;
        v.extend_from_slice(&p.bgra[a..a + (side * 4) as usize]);
    }
    let q = Pixels { w: side, h: side, bgra: v }.fit(128);
    let n = q.w as usize;
    let turn = orientation(path);
    if q.w != q.h || !matches!(turn, 3 | 6 | 8) {
        return Some(q);
    }
    let mut r = vec![0u8; q.bgra.len()];
    for y in 0..n {
        for x in 0..n {
            let (sx, sy) = match turn {
                3 => (n - 1 - x, n - 1 - y),
                6 => (y, n - 1 - x),
                _ => (n - 1 - y, x),
            };
            r[(y * n + x) * 4..][..4].copy_from_slice(&q.bgra[(sy * n + sx) * 4..][..4]);
        }
    }
    Some(Pixels { w: q.w, h: q.h, bgra: r })
}
impl Photo {
    fn load(&mut self) {
        if let Some(files) = self.files.as_ref().filter(|f| !f.is_empty() && os::unix() - self.scanned_at < 300.0) {
            self.index = self.index.rem_euclid(files.len() as i64);
            let path = &files[self.index as usize];
            if let Some(hit) = self.cache.get(path) {
                self.current = Some(hit.clone());
                self.shown = path.clone();
                return;
            }
        } else {
            self.files = None;
            self.scanned_at = os::unix();
        }
        self.loading = true;
        let (dir, known, at, out) = (self.folder.clone(), self.files.clone(), self.index, self.done.clone());
        std::thread::spawn(move || {
            let files = known.unwrap_or_else(|| scan_pictures(&dir, &["jpg", "jpeg", "png", "bmp", "gif"], 500).unwrap_or_default());
            let mut r = Loaded { folder: dir, path: String::new(), files, thumb: None };
            let n = r.files.len() as i64;
            for i in 0..n.min(5) {
                // skip unreadable files
                let p = r.files[(at + i).rem_euclid(n) as usize].clone();
                if let Some(t) = square_thumb(&p) {
                    r.thumb = Some(t);
                    r.path = p;
                    break;
                }
            }
            if let Ok(mut o) = out.lock() {
                *o = Some(r);
            }
        });
    }
}
impl Widget for Photo {
    fn meta(&self) -> &'static Meta {
        meta!("photo", "Photo Frame", "Media and fun", false, "Cycles through the photos in a folder (Pictures by default) every 15 seconds.")
    }
    fn tick(&mut self, _cx: &mut Cx) {
        let r = self.done.lock().ok().and_then(|mut d| d.take());
        if let Some(r) = r {
            self.loading = false;
            if r.folder == self.folder {
                let empty = r.files.is_empty();
                self.files = Some(r.files);
                if let Some(img) = r.thumb.and_then(Img::from_pixels) {
                    if self.cache.len() >= 24 {
                        self.cache.clear();
                    }
                    let img = Rc::new(img);
                    self.cache.insert(r.path.clone(), img.clone());
                    self.current = Some(img);
                    self.shown = r.path;
                } else if empty {
                    self.current = None;
                    self.shown.clear();
                }
            }
        }
        let f = photo_folder();
        if f != self.folder {
            self.folder = f;
            self.files = None;
            self.index = 0;
            self.current = None;
            self.shown.clear();
            self.next_at = 0.0;
        }
        if self.loading || os::unix() < self.next_at {
            return;
        }
        if self.next_at != 0.0 {
            self.index += 1;
        }
        self.next_at = os::unix() + 15.0;
        self.load();
    }
    fn sig(&mut self) -> String {
        self.shown.clone()
    }
    fn draw(&mut self, t: &mut Tile) {
        match &self.current {
            Some(img) => t.cover(img),
            None => {
                t.plate(rgb(0x5AAAFA), rgb(0x2864C8));
                let s = t.s;
                t.mid("Photos", s * 0.2, true, WHITE, 0.0, s);
            }
        }
    }
    fn rows(&mut self, cx: &mut Cx) -> Vec<Row> {
        self.tick(cx);
        let count = match &self.files {
            None => "Loading...".to_string(),
            Some(f) if f.is_empty() => "No photos found".to_string(),
            Some(f) => format!("{} of {}", self.index.rem_euclid(f.len() as i64) + 1, f.len()),
        };
        vec![
            Row::title("Photo Frame"),
            Row::line(os::clean(&os::file_name(&photo_folder())), count),
            Row::line(os::clean(&os::file_name(&self.shown)), ""),
            Row::buttons([("Previous", 1), ("Next", 2)]),
            Row::buttons([("Choose folder", 3), ("Open photo", 4)]),
        ]
    }
    fn act(&mut self, id: u32, cx: &mut Cx) {
        match id {
            1 | 2 => {
                if !self.loading && self.files.as_ref().map(|f| !f.is_empty()).unwrap_or(false) {
                    self.index += if id == 1 { -1 } else { 1 };
                    self.next_at = os::unix() + 15.0;
                    self.load();
                }
            }
            3 => cx.0.push(Fx::PickFolder { title: "Photo Frame folder", initial: photo_folder(), id: 3 }),
            _ => {
                if !self.shown.is_empty() {
                    cx.open(self.shown.clone());
                }
            }
        }
    }
    fn prompted(&mut self, _id: u32, text: String, _cx: &mut Cx) {
        os::set_opt("widget-photo-dir", &text);
    }
}
