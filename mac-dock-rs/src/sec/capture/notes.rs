//! Quick notes and reminders (C# IslandNotes.cs) and the Quick Note card's text (IslandQuickNote.cs). The small editor
//! window is the local stand-in until the Smart Stack exposes its shared text box.
use super::util::{self, DAY, SEC};
use crate::gfx::*;
use crate::sec::stack::textbox::TextBox;
use crate::util::log;
use std::cell::RefCell;
use std::path::PathBuf;
use std::time::Instant;
use windows::Win32::Foundation::*;
use windows::Win32::UI::Input::KeyboardAndMouse::*;
use windows::Win32::UI::WindowsAndMessaging::*;

pub const YELLOW: u32 = 0xFFFFD60A;

// ---------- reminders ----------

#[derive(Clone, Debug)]
pub struct Note {
    /// .NET local ticks; 0 = plain note.
    pub due: i64,
    pub alerted: bool,
    pub text: String,
}
impl Note {
    pub fn when(&self) -> String {
        if self.due == 0 {
            return String::new();
        }
        let (day, today) = (self.due / DAY, util::now_ticks() / DAY);
        let d = util::civil(day);
        let months = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];
        let prefix = if day == today { String::new() } else if day == today + 1 { "Tomorrow ".into() } else { format!("{} {} ", d.d, months[(d.m - 1) as usize]) };
        prefix + &clock(self.due)
    }
}
pub fn clock(t: i64) -> String {
    let s = t % DAY / SEC;
    let (h, m) = (s / 3600, s / 60 % 60);
    format!("{}:{:02} {}", (h + 11) % 12 + 1, m, if h < 12 { "AM" } else { "PM" })
}

fn notes_path() -> PathBuf {
    crate::util::data_dir().join("island-notes.txt")
}
thread_local! { static ITEMS: RefCell<Option<Vec<Note>>> = RefCell::new(None); }

fn load() -> Vec<Note> {
    let Ok(t) = std::fs::read_to_string(notes_path()) else { return vec![] };
    t.trim_start_matches('\u{feff}')
        .lines()
        .filter_map(|l| {
            let mut p = l.splitn(3, '|');
            let due: i64 = p.next()?.parse().ok().filter(|v| *v >= 0)?;
            let alerted = p.next()? == "1";
            Some(Note { due, alerted, text: p.next()?.to_string() })
        })
        .collect()
}
fn save(v: &[Note]) {
    let mut s = String::from("\u{feff}");
    for n in v {
        s += &format!("{}|{}|{}\r\n", n.due, if n.alerted { 1 } else { 0 }, n.text);
    }
    let tmp = notes_path().with_extension("txt.tmp");
    if let Err(e) = std::fs::write(&tmp, s).and_then(|_| std::fs::rename(&tmp, notes_path())) {
        log(&format!("Island notes: {}", e));
    }
}
fn items_mut<R>(f: impl FnOnce(&mut Vec<Note>) -> R) -> R {
    ITEMS.with(|i| f(i.borrow_mut().get_or_insert_with(load)))
}
pub fn items() -> Vec<Note> {
    items_mut(|v| v.clone())
}
pub fn count() -> usize {
    items_mut(|v| v.len())
}
/// Adds a note typed as one line; false when there is nothing to keep.
pub fn add(input: &str) -> bool {
    let Some(n) = parse(input, util::now_ticks()) else { return false };
    items_mut(|v| {
        v.insert(0, n);
        save(v);
    });
    super::redraw_island();
    true
}
pub fn remove(i: usize) {
    items_mut(|v| {
        if i < v.len() {
            v.remove(i);
            save(v);
        }
    })
}

/// The first reminder that is due and not yet announced; marks it announced.
pub fn take_due() -> Option<Note> {
    let now = util::now_ticks();
    items_mut(|v| {
        let n = v.iter_mut().find(|n| !n.alerted && n.due != 0 && n.due <= now)?;
        n.alerted = true;
        let n = n.clone();
        save(v);
        Some(n)
    })
}

// ----- the time phrase: "in 10 min", "tomorrow 9am", "at 5pm", "5:30 pm" -----

fn word(c: char) -> bool {
    c.is_alphanumeric() || c == '_'
}
struct Scan<'a> {
    c: &'a [char],
    i: usize,
}
impl Scan<'_> {
    fn ws(&mut self) -> bool {
        let a = self.i;
        while self.i < self.c.len() && self.c[self.i].is_whitespace() {
            self.i += 1;
        }
        self.i > a
    }
    fn lit(&mut self, s: &str) -> bool {
        let n = s.chars().count();
        if self.i + n <= self.c.len() && s.chars().zip(&self.c[self.i..]).all(|(a, b)| a == b.to_ascii_lowercase()) {
            self.i += n;
            true
        } else {
            false
        }
    }
    fn num(&mut self, max: usize) -> Option<i64> {
        let a = self.i;
        while self.i < self.c.len() && self.i - a < max && self.c[self.i].is_ascii_digit() {
            self.i += 1;
        }
        self.c[a..self.i].iter().collect::<String>().parse().ok()
    }
    fn end_word(&self) -> bool {
        self.i >= self.c.len() || !word(self.c[self.i])
    }
    /// h[:mm] [am|pm|a.m.|p.m.] as (hour, minute, "am"/"pm"/"").
    fn clock(&mut self) -> Option<(i64, i64, &'static str)> {
        let h = self.num(2)?;
        let mut m = 0;
        let save = self.i;
        if self.lit(":") {
            let a = self.i;
            match self.num(2) {
                Some(v) if self.i - a == 2 => m = v,
                _ => self.i = save,
            }
        }
        let save = self.i;
        self.ws();
        let ap = if self.lit("am") || self.lit("a.m.") { "am" } else if self.lit("pm") || self.lit("p.m.") { "pm" } else { "" };
        if ap.is_empty() {
            self.i = save;
        }
        // (?![\w:])
        (self.i >= self.c.len() || !(word(self.c[self.i]) || self.c[self.i] == ':')).then_some((h, m, ap))
    }
}
fn time_of((mut h, m, ap): (i64, i64, &str)) -> Option<i64> {
    if m > 59 || h > 23 || (!ap.is_empty() && !(1..=12).contains(&h)) {
        return None;
    }
    if ap == "pm" && h < 12 {
        h += 12;
    }
    if ap == "am" && h == 12 {
        h = 0;
    }
    Some((h * 3600 + m * 60) * SEC)
}

/// None when there is nothing to keep.
pub fn parse(input: &str, now: i64) -> Option<Note> {
    let text = input.replace(['\r', '\n'], " ").trim().to_string();
    if text.is_empty() {
        return None;
    }
    let c: Vec<char> = text.chars().collect();
    let boundary = |i: usize| i == 0 || !word(c[i - 1]);
    let today = now / DAY * DAY;
    let find = |f: &dyn Fn(&mut Scan) -> Option<i64>| (0..c.len()).find_map(|i| {
        let mut s = Scan { c: &c, i };
        f(&mut s).map(|v| (i, s.i, v))
    });
    // 1. "in N unit"
    let found = find(&|s| {
        if !boundary(s.i) || !s.lit("in") || !s.ws() {
            return None;
        }
        let v = s.num(4)?;
        s.ws();
        for (u, secs) in [("seconds", 1), ("second", 1), ("secs", 1), ("sec", 1), ("minutes", 60), ("minute", 60), ("mins", 60), ("min", 60), ("m", 60), ("hours", 3600), ("hour", 3600), ("hrs", 3600), ("hr", 3600), ("h", 3600), ("days", 86400), ("day", 86400), ("d", 86400)] {
            let at = s.i;
            if s.lit(u) && s.end_word() {
                return Some(now + v * secs * SEC);
            }
            s.i = at;
        }
        None
    })
    // 2. "tomorrow [at] [time]"
    .or_else(|| {
        find(&|s| {
            if !boundary(s.i) || !s.lit("tomorrow") || !s.end_word() {
                return None;
            }
            let end = s.i;
            if s.ws() {
                let at = s.i;
                if !(s.lit("at") && s.ws()) {
                    s.i = at;
                }
                if let Some(k) = s.clock() {
                    return time_of(k).map(|t| today + DAY + t); // a bad time drops the whole phrase
                }
            }
            s.i = end;
            Some(today + DAY + 9 * 3600 * SEC)
        })
    })
    // 3. "at time", else a bare "5pm"
    .or_else(|| {
        let next = |h: i64, ap: &str, t: i64| {
            let mut due = today + t;
            // "at 5" with no am/pm means the next 5 o'clock.
            if ap.is_empty() && h < 12 && due <= now && due + DAY / 2 > now {
                due += DAY / 2;
            }
            if due <= now {
                due += DAY;
            }
            due
        };
        find(&|s| {
            if !boundary(s.i) || !s.lit("at") || !s.ws() {
                return None;
            }
            let k = s.clock()?;
            time_of(k).map(|t| next(k.0, k.2, t))
        })
        .or_else(|| {
            find(&|s| {
                if s.i > 0 && (word(c[s.i - 1]) || c[s.i - 1] == ':') {
                    return None;
                }
                let k = s.clock()?;
                if k.2.is_empty() {
                    return None;
                }
                time_of(k).map(|t| next(k.0, k.2, t))
            })
        })
    });
    let (mut due, mut t) = (0, text.clone());
    if let Some((a, b, v)) = found {
        due = v;
        t = format!("{} {}", c[..a].iter().collect::<String>(), c[b..].iter().collect::<String>()).trim().to_string();
    }
    for p in ["remind me to", "remind me"] {
        if t.len() >= p.len() && t.is_char_boundary(p.len()) && t[..p.len()].eq_ignore_ascii_case(p) && !t[p.len()..].starts_with(word) {
            t = t[p.len()..].to_string();
            break;
        }
    }
    let t = t.split_whitespace().collect::<Vec<_>>().join(" ");
    let mut t = t.trim_matches([' ', ',', '-', ':']).to_string();
    if t.is_empty() {
        if due == 0 {
            return None;
        }
        t = "Reminder".into();
    }
    let mut ch = t.chars();
    let first = ch.next()?;
    let text = first.to_uppercase().chain(ch).collect();
    Some(Note { due, alerted: false, text })
}

// ---------- the one Quick Note, shared with the dock widget (widget-note.txt) ----------

pub const LIMIT: usize = 2000;
thread_local! { static QUICK: RefCell<(Option<std::time::SystemTime>, String, Option<Instant>)> = RefCell::new((None, String::new(), None)); }

fn quick_path() -> PathBuf {
    crate::util::data_dir().join("widget-note.txt")
}
/// The note with "\n" line ends; re-read when the file changes (checked twice a second at most).
pub fn quick() -> String {
    QUICK.with(|q| {
        let mut q = q.borrow_mut();
        if q.2.map(|t| t.elapsed().as_millis() >= 500).unwrap_or(true) {
            let mut f = quick_path();
            // A note left in the earlier Sticky note card carries over when there is no widget note yet.
            if !f.exists() {
                f = crate::util::data_dir().join("island-sticky.txt");
            }
            let t = std::fs::metadata(&f).and_then(|m| m.modified()).ok();
            if q.2.is_none() || t != q.0 {
                q.1 = std::fs::read_to_string(&f).map(|s| s.trim_start_matches('\u{feff}').replace("\r\n", "\n").replace('\r', "\n")).unwrap_or_default();
                q.0 = t;
            }
            q.2 = Some(Instant::now());
        }
        q.1.clone()
    })
}
pub fn set_quick(text: &str) {
    if let Err(e) = std::fs::write(quick_path(), format!("\u{feff}{}", text.replace('\n', "\r\n"))) {
        log(&format!("Quick note: {}", e));
    }
    let t = std::fs::metadata(quick_path()).and_then(|m| m.modified()).ok();
    QUICK.with(|q| *q.borrow_mut() = (t, text.to_string(), Some(Instant::now())));
}

/// Where each shown line begins (char index): breaks at "\n", otherwise after the last space that fits.
pub fn wrap(text: &[char], width: f32, mut cw: impl FnMut(char) -> f32) -> Vec<usize> {
    let mut starts = vec![0];
    let mut space: Option<usize> = None;
    let mut x = 0.0;
    for i in 0..text.len() {
        let ch = text[i];
        if ch == '\n' {
            starts.push(i + 1);
            x = 0.0;
            space = None;
            continue;
        }
        x += cw(ch);
        if x > width && i > *starts.last().unwrap() {
            let at = space.map(|s| s + 1).unwrap_or(i);
            starts.push(at);
            x = text[at..=i].iter().map(|&c| cw(c)).sum();
            space = None;
        }
        if ch == ' ' {
            space = Some(i);
        }
    }
    starts
}

/// Caret, undo and copy state shared by the card and the editor.
#[derive(Default)]
pub struct Ed {
    pub caret: usize,
    pub top: usize,
    pub undo: Option<String>,
    pub copied: Option<Instant>,
    /// Lines as last drawn: (rect y, start index, x offsets of every caret position).
    pub lines: Vec<(f32, usize, Vec<f32>)>,
    pub starts: Vec<usize>,
}
impl Ed {
    pub fn copied_now(&self) -> bool {
        self.copied.map(|t| t.elapsed().as_secs_f32() < 1.2).unwrap_or(false)
    }
    pub fn clear(&mut self, buf: &mut Vec<char>) {
        if let Some(back) = self.undo.take() {
            *buf = back.chars().collect();
            self.caret = buf.len();
        } else if !buf.is_empty() {
            self.undo = Some(buf.iter().collect());
            buf.clear();
            self.caret = 0;
        }
    }
    pub fn insert(&mut self, buf: &mut Vec<char>, s: &str, limit: usize) {
        let at = self.caret.min(buf.len());
        let add: Vec<char> = s.chars().take(limit.saturating_sub(buf.len())).collect();
        if !add.is_empty() {
            self.caret = at + add.len();
            buf.splice(at..at, add);
            self.undo = None;
        }
    }
    /// Draws the note into `r`; `typing` shows the caret and scrolls to it.
    #[allow(clippy::too_many_arguments)]
    pub fn draw(&mut self, g: &mut Gfx, text: &[char], r: (f32, f32, f32, f32), s: f32, typing: bool, blink: bool, ink: u32, dim: u32) {
        let (x, y, w, h) = r;
        let (size, lh) = (13.0 * s, 18.0 * s);
        let rows = ((h / lh) as usize).max(1);
        let mut widths = std::collections::HashMap::new();
        let mut cw = |c: char| *widths.entry(c).or_insert_with(|| g.measure(c.encode_utf8(&mut [0; 4]), size, false));
        self.starts = wrap(text, w - 4.0, &mut cw);
        let caret = self.caret.min(text.len());
        let caret_line = self.starts.iter().rposition(|&a| a <= caret).unwrap_or(0);
        let mut top = 0;
        if typing {
            if caret_line < self.top {
                self.top = caret_line;
            }
            if caret_line >= self.top + rows {
                self.top = caret_line + 1 - rows;
            }
            self.top = self.top.min(self.starts.len().saturating_sub(rows));
            top = self.top;
        }
        self.lines.clear();
        for i in top..self.starts.len().min(top + rows) {
            let from = self.starts[i];
            let to = self.starts.get(i + 1).copied().unwrap_or(text.len());
            let mut line = &text[from..to];
            if line.last() == Some(&'\n') {
                line = &line[..line.len() - 1];
            }
            let mut acc = 0.0;
            let mut xs = vec![0.0];
            for &c in line {
                acc += cw(c);
                xs.push(acc);
            }
            self.lines.push((y + (i - top) as f32 * lh, from, xs));
        }
        if text.is_empty() && !typing {
            g.text("Click to type a note", x, y, w, lh, size, false, 0, true, false, dim);
        }
        for (k, (ly, from, xs)) in self.lines.iter().enumerate() {
            let i = top + k;
            let mut shown: String = text[*from..*from + xs.len() - 1].iter().collect();
            if !typing && k == rows - 1 && i + 1 < self.starts.len() {
                shown = format!("{}…", shown.trim_end());
            }
            g.text(&shown, x, *ly, w + 20.0, lh, size, false, 0, true, false, ink);
            if typing && blink && i == caret_line {
                // measured as one run, so the caret sits where the glyphs are
                let before: String = text[*from..caret.min(text.len())].iter().collect();
                let cx = x + if before.is_empty() { 0.0 } else { g.measure(&before, size, false) };
                g.line(cx + 0.5, ly + 2.0 * s, cx + 0.5, ly + lh - 2.0 * s, 1.6 * s, YELLOW);
            }
        }
    }
    /// Caret position for a click at (px, py) relative to the same origin as draw().
    pub fn place(&mut self, px: f32, py: f32, x: f32, s: f32, len: usize) {
        self.caret = len;
        if let Some((_, from, xs)) = self.lines.iter().find(|l| py >= l.0 && py < l.0 + 18.0 * s) {
            let col = (0..xs.len() - 1).take_while(|&i| x + (xs[i] + xs[i + 1]) / 2.0 < px).count();
            self.caret = (from + col).min(len);
        }
    }
}

// ---------- editor window ----------

#[derive(Clone, Copy, PartialEq)]
pub enum Purpose {
    /// The saved Quick Note (saves on every change).
    Quick,
    /// One line: a new note or reminder.
    NewReminder,
    /// One line: custom size limit in KB.
    Kb,
    /// One line: exact pixel size "WxH".
    Pixels,
}

struct Editor {
    hwnd: HWND,
    purpose: Purpose,
    buf: Vec<char>,
    ed: Ed,
    blink: bool,
    s: f32,
    w: i32,
    h: i32,
    x: i32,
    y: i32,
    back: HWND,
    high: u16,
    /// The one-line prompts use the stack's shared text box.
    line: TextBox,
}
thread_local! { static EDIT: RefCell<Option<Editor>> = RefCell::new(None); }

pub fn editing() -> bool {
    EDIT.with(|e| e.try_borrow().map(|e| e.is_some()).unwrap_or(true))
}

pub fn edit(purpose: Purpose) {
    close(false);
    let (_, wa, s) = super::shot::monitor_at(super::shot::cursor());
    let quick_note = purpose == Purpose::Quick;
    let (w, h) = ((420.0 * s) as i32, ((if quick_note { 190.0 } else { 78.0 }) * s) as i32);
    let c = super::shot::cursor();
    let (x, y) = if purpose == Purpose::NewReminder {
        (wa.left + (wa.right - wa.left - w) / 2, wa.top + (8.0 * s) as i32)
    } else {
        ((c.x - w / 2).min(wa.right - w).max(wa.left), (c.y - (40.0 * s) as i32).min(wa.bottom - h).max(wa.top))
    };
    let buf: Vec<char> = match purpose {
        Purpose::Quick => quick().chars().collect(),
        Purpose::NewReminder => vec![],
        Purpose::Kb => util::os("img-kb", "50").chars().collect(),
        Purpose::Pixels => {
            let v = util::os("img-size", "keep");
            (if v == "keep" { "600x600".into() } else { v }).chars().collect()
        }
    };
    let back = unsafe { GetForegroundWindow() };
    let hwnd = crate::win::create(super::ID_EDITOR, true, true, false, false, x, y, w, h);
    let ed = Ed { caret: buf.len(), ..Default::default() };
    let mut line = TextBox::new(200);
    line.sync(&buf.iter().collect::<String>());
    EDIT.with(|e| *e.borrow_mut() = Some(Editor { hwnd, purpose, buf, ed, blink: true, s, w, h, x, y, back, high: 0, line }));
    draw();
    unsafe {
        let _ = ShowWindow(hwnd, SW_SHOW);
        let _ = SetForegroundWindow(hwnd);
        let _ = SetFocus(Some(hwnd));
        SetTimer(Some(hwnd), 1, 530, None);
    }
}

fn close(give_back: bool) {
    let Some(e) = EDIT.with(|e| e.borrow_mut().take()) else { return };
    unsafe {
        if give_back && !e.back.is_invalid() && GetForegroundWindow() == e.hwnd {
            let _ = SetForegroundWindow(e.back);
        }
        let _ = DestroyWindow(e.hwnd);
    }
    super::redraw_island();
}

/// Button rectangles in the header: (x, y, w, h).
fn buttons(w: i32, s: f32) -> [(f32, f32, f32, f32); 2] {
    let r = w as f32 - 18.0 * s;
    [(r - 56.0 * s, 8.0 * s, 56.0 * s, 24.0 * s), (r - 118.0 * s, 8.0 * s, 56.0 * s, 24.0 * s)]
}

fn draw() {
    EDIT.with(|e| {
        let Ok(mut e) = e.try_borrow_mut() else { return };
        let Some(e) = e.as_mut() else { return };
        let s = e.s;
        let (w, h) = (e.w as f32, e.h as f32);
        let Some(mut g) = Gfx::new(e.w, e.h) else { return };
        g.fill_round(0.0, 0.0, w, h, 22.0 * s, argb(248, 10, 10, 12));
        g.stroke_round(0.5, 0.5, w - 1.0, h - 1.0, 22.0 * s, 1.0, argb(40, 255, 255, 255));
        let title = match e.purpose {
            Purpose::Quick => "Quick Note",
            Purpose::NewReminder => "Note or reminder  ·  Return saves",
            Purpose::Kb => "Largest file size in KB  ·  Return saves",
            Purpose::Pixels => "Exact size, width x height  ·  Return saves",
        };
        g.text(title, 18.0 * s, 8.0 * s, w - 150.0 * s, 24.0 * s, 13.0 * s, true, 0, true, false, YELLOW);
        if e.purpose == Purpose::Quick {
            let b = buttons(e.w, s);
            for (r, t) in b.iter().zip([if e.ed.undo.is_some() { "Undo" } else { "Clear" }, if e.ed.copied_now() { "Copied" } else { "Copy" }]) {
                g.fill_round(r.0, r.1, r.2, r.3, r.3 / 2.0, argb(40, 255, 255, 255));
                g.text(t, r.0, r.1, r.2, r.3, 11.5 * s, false, 1, true, false, 0xFFFFFFFF);
            }
        }
        let box_ = (18.0 * s, 40.0 * s, w - 36.0 * s, h - 48.0 * s);
        if e.purpose == Purpose::Quick {
            let buf = e.buf.clone();
            e.ed.draw(&mut g, &buf, box_, s, true, e.blink, 0xFFFFFFFF, argb(150, 235, 235, 245));
        } else {
            e.line.draw(&mut g, box_, 13.0 * s, 0xFFFFFFFF, 0xFF0A84FF, "Type here", argb(150, 235, 235, 245), true);
        }
        g.present_layered(e.hwnd, e.x, e.y, 255);
    });
}

enum Do {
    Nothing,
    Redraw,
    Close(bool),
    Submit(Purpose, String),
}

pub unsafe fn proc(h: HWND, m: u32, wp: WPARAM, lp: LPARAM) -> LRESULT {
    let act = EDIT.with(|cell| {
        let Ok(mut e) = cell.try_borrow_mut() else { return None };
        let Some(e) = e.as_mut() else { return None };
        if e.hwnd != h {
            return None;
        }
        let quick_note = e.purpose == Purpose::Quick;
        let limit = LIMIT;
        if !quick_note {
            return Some(match m {
                WM_TIMER => Do::Redraw,
                WM_ACTIVATE if wp.0 & 0xFFFF == 0 => Do::Close(false),
                WM_KEYDOWN if wp.0 == VK_ESCAPE.0 as usize => Do::Close(true),
                WM_KEYDOWN if wp.0 == VK_RETURN.0 as usize => Do::Submit(e.purpose, e.line.text()),
                WM_KEYDOWN | WM_CHAR => if e.line.message(m, wp) { Do::Redraw } else { Do::Nothing },
                WM_LBUTTONDOWN => {
                    e.line.click(crate::win::lparam_xy(lp).0 as f32);
                    Do::Redraw
                }
                _ => return None,
            });
        }
        let changed = |e: &mut Editor| {
            if e.purpose == Purpose::Quick {
                set_quick(&e.buf.iter().collect::<String>());
            }
            e.blink = true;
            Do::Redraw
        };
        Some(match m {
            WM_TIMER => {
                e.blink = !e.blink;
                Do::Redraw
            }
            WM_ACTIVATE if wp.0 & 0xFFFF == 0 => Do::Close(false),
            WM_CHAR => {
                let u = wp.0 as u16;
                if (0xD800..0xDC00).contains(&u) {
                    e.high = u;
                    return Some(Do::Nothing);
                }
                let s = if (0xDC00..0xE000).contains(&u) { String::from_utf16_lossy(&[e.high, u]) } else { String::from_utf16_lossy(&[u]) };
                if s.chars().any(|c| c.is_control()) {
                    return Some(Do::Nothing);
                }
                e.ed.insert(&mut e.buf, &s, limit);
                changed(e)
            }
            WM_LBUTTONDOWN => {
                let (px, py) = crate::win::lparam_xy(lp);
                let (px, py) = (px as f32, py as f32);
                let hit = buttons(e.w, e.s).iter().position(|r| px >= r.0 && px < r.0 + r.2 && py >= r.1 && py < r.1 + r.3);
                match hit {
                    Some(0) if quick_note => {
                        e.ed.clear(&mut e.buf);
                        changed(e)
                    }
                    Some(1) if quick_note => {
                        if !e.buf.is_empty() && util::copy_text(&e.buf.iter().collect::<String>().replace('\n', "\r\n")) {
                            e.ed.copied = Some(Instant::now());
                        }
                        Do::Redraw
                    }
                    _ => {
                        e.ed.place(px, py, 18.0 * e.s, e.s, e.buf.len());
                        e.blink = true;
                        Do::Redraw
                    }
                }
            }
            WM_KEYDOWN => {
                let ctrl = GetKeyState(VK_CONTROL.0 as i32) < 0 && GetKeyState(VK_MENU.0 as i32) >= 0; // AltGr types characters
                let at = e.ed.caret.min(e.buf.len());
                match VIRTUAL_KEY(wp.0 as u16) {
                    VK_ESCAPE => Do::Close(true),
                    VK_RETURN => {
                        e.ed.insert(&mut e.buf, "\n", limit);
                        changed(e)
                    }
                    VK_BACK if at > 0 => {
                        e.buf.remove(at - 1);
                        e.ed.caret = at - 1;
                        e.ed.undo = None;
                        changed(e)
                    }
                    VK_DELETE if at < e.buf.len() => {
                        e.buf.remove(at);
                        e.ed.undo = None;
                        changed(e)
                    }
                    k @ (VK_LEFT | VK_RIGHT | VK_HOME | VK_END | VK_UP | VK_DOWN) => {
                        e.ed.caret = match k {
                            VK_LEFT => at.saturating_sub(1),
                            VK_RIGHT => (at + 1).min(e.buf.len()),
                            VK_HOME => e.buf[..at].iter().rposition(|&c| c == '\n').map(|i| i + 1).unwrap_or(0),
                            VK_END => e.buf[at..].iter().position(|&c| c == '\n').map(|i| at + i).unwrap_or(e.buf.len()),
                            _ => {
                                let st = &e.ed.starts;
                                let line = st.iter().rposition(|&a| a <= at).unwrap_or(0);
                                let to = if k == VK_UP { line.checked_sub(1) } else { Some(line + 1).filter(|&l| l < st.len()) };
                                match to {
                                    Some(to) => {
                                        let end = st.get(to + 1).map(|v| v - 1).unwrap_or(e.buf.len());
                                        (st[to] + at - st[line]).min(end).max(st[to])
                                    }
                                    None => at,
                                }
                            }
                        };
                        e.blink = true;
                        Do::Redraw
                    }
                    VIRTUAL_KEY(0x43) if ctrl => {
                        if util::copy_text(&e.buf.iter().collect::<String>().replace('\n', "\r\n")) {
                            e.ed.copied = Some(Instant::now());
                        }
                        Do::Redraw
                    }
                    VIRTUAL_KEY(0x56) if ctrl => {
                        if let Some(t) = util::paste_text() {
                            let t = t.replace('\r', "").replace('\t', " ");
                            e.ed.insert(&mut e.buf, &t, limit);
                        }
                        changed(e)
                    }
                    _ => Do::Nothing,
                }
            }
            _ => return None,
        })
    });
    match act {
        None => DefWindowProcW(h, m, wp, lp),
        Some(a) => {
            match a {
                Do::Nothing => {}
                Do::Redraw => draw(),
                Do::Close(back) => close(back),
                Do::Submit(p, t) => {
                    close(true);
                    match p {
                        Purpose::NewReminder => {
                            if add(&t) {
                                super::pop("Saved", t.trim(), 0);
                            }
                        }
                        Purpose::Kb => {
                            if let Ok(v) = t.trim().parse::<u32>() {
                                if v > 0 && v <= 100000 {
                                    util::set("img-kb", &v.to_string());
                                }
                            }
                        }
                        Purpose::Pixels => {
                            if let Some((a, b)) = super::imaging::parse_size(&t) {
                                util::set("img-size", &format!("{}x{}", a, b));
                            }
                        }
                        Purpose::Quick => {}
                    }
                }
            }
            LRESULT(0)
        }
    }
}
