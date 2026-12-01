//! Calculator (C# IslandCalc), clipboard with pins (IslandClipboard / IslandClipPins), focus timer (IslandPomodoro)
//! and weather (WeatherData; network off unless "Weather from the internet" is switched on) cards.
use super::*;
use std::sync::atomic::{AtomicBool, Ordering::SeqCst};
use std::sync::Mutex;
use std::time::{Duration, Instant};
use windows::Win32::Foundation::{HANDLE, HGLOBAL};
use windows::Win32::System::DataExchange::*;
use windows::Win32::System::Memory::*;

pub fn make(id: &str) -> Option<Box<dyn Card>> {
    Some(match id {
        "calc" => Box::new(Calc { hits: Hits::default(), input: String::new(), copied: false }),
        "clipboard" => Box::new(Clipboard { hits: Hits::default() }),
        "pomodoro" => Box::new(Pomodoro(Hits::default())),
        "weather" => Box::new(WeatherCard),
        _ => return None,
    })
}

// ---------- calculator: expressions and unit conversion (currency and translation need the network, not ported) ----------

struct Parser<'a> {
    s: &'a [char],
    i: usize,
    depth: u32,
}
impl Parser<'_> {
    fn peek(&self) -> char {
        self.s.get(self.i).copied().unwrap_or('\0')
    }
    /// (value, was a bare percentage)
    fn sum(&mut self) -> Option<(f64, bool)> {
        self.depth += 1;
        if self.depth > 60 {
            return None;
        }
        let (mut v, mut pct) = self.product()?;
        while matches!(self.peek(), '+' | '-') {
            let op = self.peek();
            self.i += 1;
            let (mut r, rp) = self.product()?;
            if rp {
                r *= v; // 50 + 10% = 55
            }
            v = if op == '+' { v + r } else { v - r };
            pct = false;
        }
        self.depth -= 1;
        Some((v, pct))
    }
    fn product(&mut self) -> Option<(f64, bool)> {
        let (mut v, mut pct) = self.unary()?;
        while matches!(self.peek(), '*' | '/' | 'm' | '(') {
            let op = if self.peek() == '(' {
                '*'
            } else {
                self.i += 1;
                self.s[self.i - 1]
            };
            let (r, _) = self.unary()?;
            v = match op {
                '*' => v * r,
                '/' => v / r,
                _ => v % r,
            };
            pct = false;
        }
        Some((v, pct))
    }
    fn unary(&mut self) -> Option<(f64, bool)> {
        if self.peek() == '-' {
            self.i += 1;
            self.depth += 1;
            if self.depth > 60 {
                return None;
            }
            let (v, p) = self.unary()?;
            self.depth -= 1;
            return Some((-v, p));
        }
        if self.peek() == '+' {
            self.i += 1;
        }
        let mut v = self.primary()?;
        let mut pct = false;
        if self.peek() == '^' {
            self.i += 1;
            v = v.powf(self.unary()?.0);
        }
        if self.peek() == '%' {
            self.i += 1;
            v /= 100.0;
            pct = true;
        }
        Some((v, pct))
    }
    fn primary(&mut self) -> Option<f64> {
        if self.peek() == '(' {
            self.i += 1;
            let (v, _) = self.sum()?;
            if self.peek() == ')' {
                self.i += 1;
            } else if self.i < self.s.len() {
                return None;
            }
            return Some(v);
        }
        if self.peek().is_alphabetic() {
            let a = self.i;
            while self.peek().is_alphabetic() {
                self.i += 1;
            }
            let name: String = self.s[a..self.i].iter().collect();
            match name.as_str() {
                "pi" | "π" => return Some(std::f64::consts::PI),
                "e" => return Some(std::f64::consts::E),
                _ => {}
            }
            self.depth += 1;
            if self.depth > 60 {
                return None;
            }
            let x = self.primary()?;
            self.depth -= 1;
            return Some(match name.as_str() {
                "sqrt" => x.sqrt(),
                "abs" => x.abs(),
                "round" => x.round(),
                "floor" => x.floor(),
                "ceil" => x.ceil(),
                "sin" => x.to_radians().sin(),
                "cos" => x.to_radians().cos(),
                "tan" => x.to_radians().tan(),
                "log" => x.log10(),
                "ln" => x.ln(),
                _ => return None,
            });
        }
        if self.peek() == '√' {
            self.i += 1;
            return Some(self.primary()?.sqrt());
        }
        let a = self.i;
        while self.peek().is_ascii_digit() || self.peek() == '.' {
            self.i += 1;
        }
        self.s[a..self.i].iter().collect::<String>().parse().ok()
    }
}

fn math(s: &str) -> Option<f64> {
    let mut e = s.to_lowercase().replace(',', "").replace('×', "*").replace('÷', "/").replace('−', "-").replace("% of", "%*").replace(" mod ", " m ");
    // "3 x 4"
    let c: Vec<char> = e.chars().collect();
    e = c.iter().enumerate().map(|(i, &ch)| {
        let before = c[..i].iter().rev().find(|c| !c.is_whitespace());
        let after = c[i + 1..].iter().find(|c| !c.is_whitespace());
        if ch == 'x' && before.map_or(false, |c| c.is_ascii_digit() || *c == ')') && after.map_or(false, |c| c.is_ascii_digit() || *c == '(') { '*' } else { ch }
    }).filter(|c| *c != ' ').collect();
    let chars: Vec<char> = e.chars().collect();
    let mut p = Parser { s: &chars, i: 0, depth: 0 };
    let (v, _) = p.sum()?;
    (p.i == chars.len() && !chars.is_empty()).then_some(v)
}

/// "#,##0.######", or scientific notation for very large and small values.
fn number(v: f64) -> Option<String> {
    if !v.is_finite() {
        return None;
    }
    if v != 0.0 && (v.abs() >= 1e15 || v.abs() < 1e-6) {
        return Some(format!("{v:.6E}"));
    }
    let t = format!("{:.6}", v.abs());
    let t = t.trim_end_matches('0').trim_end_matches('.');
    let (int, frac) = t.split_once('.').map_or((t, None), |(a, b)| (a, Some(b)));
    let mut out = String::new();
    for (i, ch) in int.chars().enumerate() {
        if i > 0 && (int.len() - i) % 3 == 0 {
            out.push(',');
        }
        out.push(ch);
    }
    if let Some(f) = frac {
        out = out + "." + f;
    }
    Some(if v < 0.0 && t != "0" { format!("-{out}") } else { out })
}

/// (kind, size in the kind's base unit, names)
const UNITS: &[(&str, f64, &str)] = &[
    ("length", 0.001, "mm,millimeter,millimeters,millimetre,millimetres"), ("length", 0.01, "cm,centimeter,centimeters,centimetre,centimetres"),
    ("length", 1.0, "m,meter,meters,metre,metres"), ("length", 1000.0, "km,kms,kilometer,kilometers,kilometre,kilometres"),
    ("length", 0.0254, "in,inch,inches"), ("length", 0.3048, "ft,foot,feet"), ("length", 0.9144, "yd,yard,yards"),
    ("length", 1609.344, "mi,mile,miles"), ("length", 1852.0, "nmi"),
    ("mass", 1e-6, "mg"), ("mass", 0.001, "g,gram,grams"), ("mass", 1.0, "kg,kgs,kilo,kilos,kilogram,kilograms"), ("mass", 1000.0, "t,tonne,tonnes"),
    ("mass", 0.028349523125, "oz,ounce,ounces"), ("mass", 0.45359237, "lb,lbs,pound,pounds"), ("mass", 6.35029318, "st,stone,stones"),
    ("volume", 0.001, "ml"), ("volume", 1.0, "l,liter,liters,litre,litres"), ("volume", 3.785411784, "gal,gallon,gallons"), ("volume", 0.946352946, "qt,quart,quarts"),
    ("volume", 0.473176473, "pt,pint,pints"), ("volume", 0.2365882365, "cup,cups"), ("volume", 0.0295735295625, "floz"), ("volume", 0.01478676478125, "tbsp"), ("volume", 0.00492892159375, "tsp"),
    ("speed", 1.0, "m/s,mps"), ("speed", 1.0 / 3.6, "km/h,kmh,kph"), ("speed", 0.44704, "mph"), ("speed", 0.514444444, "kn,knot,knots"),
    ("area", 1.0, "m2,sqm"), ("area", 1e6, "km2,sqkm"), ("area", 0.09290304, "ft2,sqft"), ("area", 4046.8564224, "acre,acres"), ("area", 10000.0, "ha,hectare,hectares"),
    ("data", 1.0, "byte,bytes"), ("data", 0.125, "bit,bits"), ("data", 1e3, "kb"), ("data", 1e6, "mb"), ("data", 1e9, "gb"), ("data", 1e12, "tb"),
    ("data", 1024.0, "kib"), ("data", 1048576.0, "mib"), ("data", 1073741824.0, "gib"), ("data", 1099511627776.0, "tib"),
    ("time", 0.001, "ms"), ("time", 1.0, "s,sec,secs,second,seconds"), ("time", 60.0, "min,mins,minute,minutes"), ("time", 3600.0, "h,hr,hrs,hour,hours"),
    ("time", 86400.0, "day,days"), ("time", 604800.0, "week,weeks"), ("time", 31557600.0, "year,years"),
    ("temp", 0.0, "c,°c,celsius"), ("temp", 1.0, "f,°f,fahrenheit"), ("temp", 2.0, "k,kelvin"),
];

/// "<expr> <unit> to <unit>"
fn convert(input: &str) -> Option<String> {
    let s = input.to_lowercase().replace("fl oz", "floz");
    let words: Vec<&str> = s.split_whitespace().collect();
    let n = words.len();
    if n < 3 || !matches!(words[n - 2], "to" | "in" | "into" | "as" | "->" | "=") {
        return None;
    }
    let b = words[n - 1];
    let head = words[..n - 2].join(" ");
    let find = |name: &str| UNITS.iter().find(|u| u.2.split(',').any(|x| x == name));
    // the source unit is the trailing run of unit characters ("5km", "5 km")
    let start = head.char_indices().find(|&(i, _)| find(&head[i..]).is_some() && !head[..i].ends_with(|c: char| c.is_alphabetic() || c == '/' || c == '°'))?.0;
    let (expr, a) = (head[..start].trim(), &head[start..]);
    let v = if expr.is_empty() { 1.0 } else { math(expr)? };
    let (ua, ub) = (find(a)?, find(b)?);
    if ua.0 != ub.0 {
        return None;
    }
    let r = if ua.0 == "temp" {
        let c = match ua.1 as u8 { 0 => v, 1 => (v - 32.0) * 5.0 / 9.0, _ => v - 273.15 };
        match ub.1 as u8 { 0 => c, 1 => c * 9.0 / 5.0 + 32.0, _ => c + 273.15 }
    } else {
        v * ua.1 / ub.1
    };
    Some(format!("{} {}", number(r)?, b))
}

/// The answer for what is typed so far.
pub fn evaluate(input: &str) -> Option<String> {
    let s = input.trim().trim_end_matches(['=', ' ', '?']);
    if s.is_empty() || s.len() > 200 {
        return None;
    }
    convert(s).or_else(|| math(s).and_then(number))
}

const KEYS: [&str; 20] = ["C", "(", ")", "÷", "7", "8", "9", "×", "4", "5", "6", "−", "1", "2", "3", "+", "0", ".", "%", "="];

struct Calc {
    hits: Hits,
    input: String,
    copied: bool,
}
impl Card for Calc {
    fn id(&self) -> &'static str {
        "calc"
    }
    fn title(&self) -> String {
        "Calculator".into()
    }
    fn sizes(&self) -> &'static [TileSize] {
        &[TileSize::Medium, TileSize::Large]
    }
    fn draw(&mut self, g: &mut Gfx, r: Rf, size: TileSize, ctx: &CardCtx) {
        self.hits.clear();
        let answer = evaluate(&self.input);
        let mut u = Ui { g, r, s: ctx.s };
        let s = ctx.s;
        u.header("Calculator", ORANGE);
        let (x, w) = (u.left(), u.inner());
        let shown = if self.input.is_empty() { "0" } else { &self.input };
        if size == TileSize::Large {
            u.text(shown, x, r.1 + 24.0 * s, w, 18.0 * s, 12.0, false, 2, SECONDARY);
            u.text(answer.as_deref().unwrap_or(""), x, r.1 + 40.0 * s, w, 28.0 * s, 22.0, true, 2, WHITE);
            self.hits.add(99, (x, r.1 + 40.0 * s, w, 28.0 * s));
            let top = r.1 + 72.0 * s;
            let (bw, bh) = ((w - 12.0 * s) / 4.0, (r.1 + r.3 - 8.0 * s - top - 16.0 * s) / 5.0);
            for (i, k) in KEYS.iter().enumerate() {
                u.button(&mut self.hits, i as u32, x + (i % 4) as f32 * (bw + 4.0 * s), top + (i / 4) as f32 * (bh + 4.0 * s), bw, bh, k, *k == "=");
            }
        } else {
            // no typing on a tile: work out whatever was copied
            u.text(shown, x, r.1 + 27.0 * s, w, 18.0 * s, 12.0, false, 0, SECONDARY);
            u.text(answer.as_deref().unwrap_or("—"), x, r.1 + 45.0 * s, w, 28.0 * s, 20.0, true, 0, WHITE);
            self.hits.add(99, (x, r.1 + 45.0 * s, w, 28.0 * s));
            u.button(&mut self.hits, 50, u.right() - 110.0 * s, r.1 + 5.0 * s, 110.0 * s, 20.0 * s, "From clipboard", false);
            u.text(if self.copied { "Copied" } else { "Click the answer to copy it" }, x, r.1 + 73.0 * s, w, 16.0 * s, 10.0, false, 0, SECONDARY);
        }
    }
    fn click(&mut self, x: f32, y: f32, _r: Rf, _size: TileSize) -> bool {
        let Some((i, _)) = self.hits.at(x, y) else { return false };
        self.copied = false;
        match i {
            99 => {
                if let Some(a) = evaluate(&self.input) {
                    clipboard_set(&a);
                    self.copied = true;
                }
            }
            50 => self.input = clipboard_get().map(|t| t.trim().chars().take(200).collect()).unwrap_or_default(),
            i => match KEYS[i as usize] {
                "C" => self.input.clear(),
                "=" => {
                    if let Some(a) = evaluate(&self.input) {
                        self.input = a.replace(',', "");
                    }
                }
                k => {
                    if self.input.chars().count() < 200 {
                        self.input.push_str(k);
                    }
                }
            },
        }
        true
    }
}

// ---------- clipboard ----------
// Recent text, kept in memory only; pinned text is saved (island-clip-pins.txt: one base64 line each, as C#).

#[derive(Clone)]
struct Clip {
    text: String,
    pinned: bool,
}
static CLIPS: Mutex<Vec<Clip>> = Mutex::new(Vec::new());
static WATCHING: AtomicBool = AtomicBool::new(false);
const MAX_CLIPS: usize = 20;

fn clipboard_get() -> Option<String> {
    unsafe {
        OpenClipboard(None).ok()?;
        let r = (|| {
            // password managers ask history tools to skip their entries
            let skip = RegisterClipboardFormatW(windows::core::w!("ExcludeClipboardContentFromMonitorProcessing"));
            if IsClipboardFormatAvailable(skip).is_ok() {
                return None;
            }
            let allow = RegisterClipboardFormatW(windows::core::w!("CanIncludeInClipboardHistory"));
            if let Ok(h) = GetClipboardData(allow) {
                let g = HGLOBAL(h.0);
                let p = GlobalLock(g) as *const u32;
                let no = !p.is_null() && GlobalSize(g) >= 4 && p.read_unaligned() == 0;
                let _ = GlobalUnlock(g);
                if no {
                    return None;
                }
            }
            let h = GetClipboardData(13).ok()?; // CF_UNICODETEXT
            let g = HGLOBAL(h.0);
            let p = GlobalLock(g) as *const u16;
            if p.is_null() {
                return None;
            }
            let s = std::slice::from_raw_parts(p, GlobalSize(g) / 2);
            let n = s.iter().position(|&c| c == 0).unwrap_or(s.len());
            let t = String::from_utf16_lossy(&s[..n]);
            let _ = GlobalUnlock(g);
            Some(t)
        })();
        let _ = CloseClipboard();
        r
    }
}

fn clipboard_set(text: &str) {
    unsafe {
        if OpenClipboard(None).is_err() {
            return;
        }
        let w = crate::util::wide(text);
        if EmptyClipboard().is_ok() {
            if let Ok(g) = GlobalAlloc(GMEM_MOVEABLE, w.len() * 2) {
                let p = GlobalLock(g) as *mut u16;
                if !p.is_null() {
                    std::ptr::copy_nonoverlapping(w.as_ptr(), p, w.len());
                    let _ = GlobalUnlock(g);
                    let _ = SetClipboardData(13, Some(HANDLE(g.0)));
                }
            }
        }
        let _ = CloseClipboard();
    }
}

const B64: &[u8] = b"ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
fn b64(data: &[u8]) -> String {
    let mut o = String::new();
    for c in data.chunks(3) {
        let n = (c[0] as u32) << 16 | (*c.get(1).unwrap_or(&0) as u32) << 8 | *c.get(2).unwrap_or(&0) as u32;
        for i in 0..4 {
            o.push(if i <= c.len() { B64[(n >> (18 - 6 * i)) as usize & 63] as char } else { '=' });
        }
    }
    o
}
fn unb64(s: &str) -> Option<Vec<u8>> {
    let (mut o, mut n, mut bits) = (vec![], 0u32, 0);
    for c in s.trim().bytes().take_while(|&c| c != b'=') {
        n = n << 6 | B64.iter().position(|&b| b == c)? as u32;
        bits += 6;
        if bits >= 8 {
            bits -= 8;
            o.push((n >> bits) as u8);
        }
    }
    Some(o)
}

fn clip_add(list: &mut Vec<Clip>, text: String) {
    if list.iter().any(|c| c.pinned && c.text == text) {
        return;
    }
    list.retain(|c| c.text != text);
    let at = list.iter().take_while(|c| c.pinned).count();
    list.insert(at, Clip { text, pinned: false });
    while list.iter().filter(|c| !c.pinned).count() > MAX_CLIPS {
        list.pop();
    }
}

pub fn clipboard_start() {
    if WATCHING.swap(true, SeqCst) {
        return;
    }
    if on("island-clippins") {
        let pins: Vec<Clip> = share_read("island-clip-pins.txt").lines().filter_map(|l| String::from_utf8(unb64(l)?).ok()).map(|text| Clip { text, pinned: true }).collect();
        *CLIPS.lock().unwrap() = pins;
    }
    // sequence number polling: no clipboard hook or listener window
    std::thread::spawn(|| {
        let mut last = unsafe { GetClipboardSequenceNumber() };
        loop {
            std::thread::sleep(Duration::from_millis(700));
            let n = unsafe { GetClipboardSequenceNumber() };
            if n == last {
                continue;
            }
            last = n;
            if !crate::config::Config::load().ob("island-clipboard", true) {
                continue;
            }
            if let Some(t) = clipboard_get().filter(|t| !t.trim().is_empty() && t.len() <= 200_000) {
                clip_add(&mut CLIPS.lock().unwrap(), t);
            }
        }
    });
}

struct Clipboard {
    hits: Hits,
}
impl Card for Clipboard {
    fn id(&self) -> &'static str {
        "clipboard"
    }
    fn title(&self) -> String {
        "Clipboard".into()
    }
    fn sizes(&self) -> &'static [TileSize] {
        &[TileSize::Medium, TileSize::Large]
    }
    fn draw(&mut self, g: &mut Gfx, r: Rf, _size: TileSize, ctx: &CardCtx) {
        let list = CLIPS.lock().unwrap().clone();
        self.hits.clear();
        let mut u = Ui { g, r, s: ctx.s };
        let s = ctx.s;
        u.header("Clipboard", TEAL);
        let (x, w) = (u.left(), u.inner());
        if list.is_empty() {
            u.text("Copy some text and it appears here", x, r.1 + 40.0 * s, w, 20.0 * s, 12.0, false, 0, SECONDARY);
            return;
        }
        u.button(&mut self.hits, 1, u.right() - 56.0 * s, r.1 + 5.0 * s, 56.0 * s, 20.0 * s, "Clear", false);
        let row = 22.0 * s;
        let n = (((r.3 - 30.0 * s) / row) as usize).max(1);
        for (i, c) in list.iter().take(n).enumerate() {
            let y = r.1 + 28.0 * s + i as f32 * row;
            let label = c.text.split_whitespace().collect::<Vec<_>>().join(" ").chars().take(120).collect::<String>();
            u.text(&label, x, y, w - 46.0 * s, row, 11.5, false, 0, WHITE);
            self.hits.add(100 + i as u32, (x, y, w, row));
            u.button(&mut self.hits, 200 + i as u32, u.right() - 40.0 * s, y + 2.0 * s, 40.0 * s, row - 4.0 * s, if c.pinned { "Unpin" } else { "Pin" }, c.pinned);
        }
    }
    fn click(&mut self, x: f32, y: f32, _r: Rf, _size: TileSize) -> bool {
        let Some((id, _)) = self.hits.at(x, y) else { return false };
        let mut list = CLIPS.lock().unwrap();
        if id == 1 {
            list.retain(|c| c.pinned);
        } else if id >= 200 {
            if let Some(c) = list.get_mut(id as usize - 200) {
                c.pinned = !c.pinned;
                list.sort_by_key(|c| !c.pinned);
                if on("island-clippins") {
                    let text: String = list.iter().filter(|c| c.pinned && c.text.len() <= 20000).map(|c| b64(c.text.as_bytes()) + "\r\n").collect();
                    share_write("island-clip-pins.txt", &text);
                }
            }
        } else if let Some(c) = list.get(id as usize - 100).cloned() {
            clipboard_set(&c.text);
        }
        true
    }
    fn tick(&mut self) -> bool {
        true
    }
}

// ---------- focus timer ----------

struct Focus {
    brk: bool,
    total: f64,
    /// seconds left while paused, else the end time
    left: f64,
    end: Option<Instant>,
}
static FOCUS: Mutex<Option<Focus>> = Mutex::new(None);

fn minutes(brk: bool) -> f64 {
    let (key, def, max) = if brk { ("island-pomo-break", 5, 60) } else { ("island-pomo-focus", 25, 180) };
    crate::app().cfg.get_opt(key).and_then(|v| v.parse::<u32>().ok()).filter(|v| (1..=max).contains(v)).unwrap_or(def) as f64
}
fn phase(brk: bool) -> Focus {
    let total = minutes(brk) * 60.0;
    Focus { brk, total, left: total, end: Some(Instant::now() + Duration::from_secs_f64(total)) }
}

struct Pomodoro(Hits);
impl Card for Pomodoro {
    fn id(&self) -> &'static str {
        "pomodoro"
    }
    fn title(&self) -> String {
        "Focus".into()
    }
    fn draw(&mut self, g: &mut Gfx, r: Rf, size: TileSize, ctx: &CardCtx) {
        let mut f = FOCUS.lock().unwrap();
        // a finished phase rolls into the next one
        if let Some(p) = f.as_ref() {
            if p.end.map_or(false, |e| Instant::now() >= e) {
                *f = Some(phase(!p.brk));
                unsafe {
                    let _ = windows::Win32::System::Diagnostics::Debug::MessageBeep(windows::Win32::UI::WindowsAndMessaging::MB_ICONASTERISK);
                }
            }
        }
        let (brk, remain, frac, running) = match f.as_ref() {
            Some(p) => {
                let remain = p.end.map_or(p.left, |e| e.saturating_duration_since(Instant::now()).as_secs_f64());
                (p.brk, remain, (1.0 - remain / p.total) as f32, p.end.is_some())
            }
            None => (false, minutes(false) * 60.0, 0.0, false),
        };
        let active = f.is_some();
        drop(f);
        self.0.clear();
        let mut u = Ui { g, r, s: ctx.s };
        let s = ctx.s;
        let col = if brk { GREEN } else { RED };
        u.header(if brk { "Break" } else { "Focus" }, col);
        let x = u.left();
        let secs = remain.ceil() as u64;
        u.ring(x + 28.0 * s, r.1 + 57.0 * s, 24.0 * s, 5.0 * s, frac, if active && !running { 0xFF8E8E93 } else { col });
        u.text(&format!("{}:{:02}", secs / 60, secs % 60), x + 66.0 * s, r.1 + 38.0 * s, 100.0 * s, 38.0 * s, 24.0, true, 0, WHITE);
        if size != TileSize::Small {
            let bx = u.right() - 64.0 * s;
            u.button(&mut self.0, 1, bx, r.1 + 32.0 * s, 64.0 * s, 22.0 * s, if running { "Pause" } else if active { "Resume" } else { "Start" }, true);
            if active {
                u.button(&mut self.0, 2, bx, r.1 + 59.0 * s, 64.0 * s, 22.0 * s, "Stop", false);
                u.button(&mut self.0, 3, bx - 70.0 * s, r.1 + 59.0 * s, 64.0 * s, 22.0 * s, "Skip", false);
            }
        }
    }
    fn click(&mut self, x: f32, y: f32, _r: Rf, size: TileSize) -> bool {
        let id = match self.0.at(x, y) {
            Some((i, _)) => i,
            None if size == TileSize::Small => 1,
            None => return false,
        };
        let mut f = FOCUS.lock().unwrap();
        match (id, f.as_mut()) {
            (1, None) => *f = Some(phase(false)),
            (1, Some(p)) => match p.end.take() {
                Some(e) => p.left = e.saturating_duration_since(Instant::now()).as_secs_f64(),
                None => p.end = Some(Instant::now() + Duration::from_secs_f64(p.left)),
            },
            (3, Some(p)) => *p = phase(!p.brk),
            _ => *f = None,
        }
        true
    }
    fn tick(&mut self) -> bool {
        FOCUS.lock().unwrap().is_some()
    }
}

// ---------- weather ----------

#[derive(Clone)]
struct Weather {
    place: String,
    lat: f64,
    lon: f64,
    temp: f64,
    code: i64,
    max: Vec<f64>,
    min: Vec<f64>,
    codes: Vec<i64>,
    dates: Vec<String>,
}
/// (data, last try, busy)
static WEATHER: Mutex<(Option<Weather>, Option<Instant>, bool)> = Mutex::new((None, None, false));

pub fn weather_place() -> Option<(f64, f64)> {
    WEATHER.lock().unwrap().0.as_ref().map(|w| (w.lat, w.lon))
}

fn weather_on() -> bool {
    crate::app().cfg.ob("island-weather-online", false)
}

fn get_json(url: &str) -> Option<serde_json::Value> {
    let mut r = ureq::get(url).call().ok()?;
    serde_json::from_str(&r.body_mut().read_to_string().ok()?).ok()
}

fn encode(s: &str) -> String {
    s.bytes().map(|b| if b.is_ascii_alphanumeric() { (b as char).to_string() } else { format!("%{b:02X}") }).collect()
}

/// weather-place ("name|lat|lon") wins, else the typed city (island-city), else London.
fn fetch(place: String, city: String) -> Option<Weather> {
    let p: Vec<&str> = place.split('|').collect();
    let (name, lat, lon) = match (p.len() == 3).then(|| (p[1].parse::<f64>().ok(), p[2].parse::<f64>().ok())) {
        Some((Some(a), Some(o))) => (p[0].to_string(), a, o),
        _ => {
            let q = if city.is_empty() { "London".to_string() } else { city };
            let geo = get_json(&format!("https://geocoding-api.open-meteo.com/v1/search?count=1&format=json&name={}", encode(&q)))?;
            let h = geo["results"].get(0)?;
            (h["name"].as_str()?.to_string(), h["latitude"].as_f64()?, h["longitude"].as_f64()?)
        }
    };
    let j = get_json(&format!("https://api.open-meteo.com/v1/forecast?latitude={lat:.2}&longitude={lon:.2}&timezone=auto&current=temperature_2m,weather_code&daily=weather_code,temperature_2m_max,temperature_2m_min&forecast_days=5"))?;
    let nums = |k: &str| j["daily"][k].as_array().map(|a| a.iter().map(|v| v.as_f64().unwrap_or(0.0)).collect::<Vec<_>>()).unwrap_or_default();
    Some(Weather {
        place: name,
        lat,
        lon,
        temp: j["current"]["temperature_2m"].as_f64()?,
        code: j["current"]["weather_code"].as_i64().unwrap_or(0),
        max: nums("temperature_2m_max"),
        min: nums("temperature_2m_min"),
        codes: nums("weather_code").iter().map(|&v| v as i64).collect(),
        dates: j["daily"]["time"].as_array().map(|a| a.iter().filter_map(|v| v.as_str().map(String::from)).collect()).unwrap_or_default(),
    })
}

fn weather_ensure() {
    let mut w = WEATHER.lock().unwrap();
    let wait = Duration::from_secs(if w.0.is_some() { 1800 } else { 120 });
    if w.2 || w.1.map_or(false, |t| t.elapsed() < wait) {
        return;
    }
    w.2 = true;
    w.1 = Some(Instant::now());
    let cfg = &crate::app().cfg;
    let (place, city) = (cfg.os("weather-place", ""), cfg.os("island-city", ""));
    std::thread::spawn(move || {
        let r = fetch(place, city);
        let mut w = WEATHER.lock().unwrap();
        if r.is_some() {
            w.0 = r;
        }
        w.2 = false;
    });
}

fn condition(code: i64) -> &'static str {
    match code {
        0 => "Clear",
        1 => "Mostly clear",
        2 => "Partly cloudy",
        3 => "Overcast",
        45 | 48 => "Fog",
        51..=57 => "Drizzle",
        61..=67 => "Rain",
        71..=77 => "Snow",
        80..=82 => "Showers",
        85 | 86 => "Snow showers",
        95.. => "Thunderstorm",
        _ => "Cloudy",
    }
}

struct WeatherCard;
impl Card for WeatherCard {
    fn id(&self) -> &'static str {
        "weather"
    }
    fn title(&self) -> String {
        "Weather".into()
    }
    fn sizes(&self) -> &'static [TileSize] {
        &[TileSize::Small, TileSize::Medium, TileSize::Large]
    }
    fn draw(&mut self, g: &mut Gfx, r: Rf, size: TileSize, ctx: &CardCtx) {
        let online = weather_on();
        if online {
            weather_ensure();
        }
        let data = if online { WEATHER.lock().unwrap().0.clone() } else { None };
        let mut u = Ui { g, r, s: ctx.s };
        let s = ctx.s;
        let (x, w) = (u.left(), u.inner());
        let Some(d) = data else {
            u.header("Weather", TEAL);
            u.text(if online { "Loading weather…" } else { "Turn on weather in Settings" }, x, r.1 + 40.0 * s, w, 20.0 * s, 12.0, false, 0, SECONDARY);
            return;
        };
        let cfg = &crate::app().cfg;
        let f = cfg.os("weather-temp", "c") == "f";
        let t = |c: f64| format!("{:.0}°", if f { c * 9.0 / 5.0 + 32.0 } else { c });
        u.header(&d.place, TEAL);
        u.text(&t(d.temp), x, r.1 + 26.0 * s, 90.0 * s, 34.0 * s, 28.0, true, 0, WHITE);
        u.text(condition(d.code), x, r.1 + 62.0 * s, if size == TileSize::Small { w } else { 110.0 * s }, 18.0 * s, 11.0, false, 0, SECONDARY);
        if size == TileSize::Small {
            return;
        }
        let n = d.max.len().min(d.min.len()).min(d.codes.len()).min(d.dates.len());
        if size == TileSize::Large {
            let mut y = r.1 + 88.0 * s;
            for i in 0..n {
                let day = if i == 0 { "Today".to_string() } else { d.dates[i].get(5..).unwrap_or("").to_string() };
                u.text(&day, x, y, 60.0 * s, 22.0 * s, 11.5, false, 0, WHITE);
                u.text(condition(d.codes[i]), x + 64.0 * s, y, w - 150.0 * s, 22.0 * s, 11.0, false, 0, SECONDARY);
                u.text(&format!("{}  {}", t(d.min[i]), t(d.max[i])), u.right() - 80.0 * s, y, 80.0 * s, 22.0 * s, 11.5, false, 2, WHITE);
                y += 22.0 * s;
            }
        } else if n > 0 {
            u.text(&format!("H {}  L {}", t(d.max[0]), t(d.min[0])), x + 100.0 * s, r.1 + 35.0 * s, w - 100.0 * s, 20.0 * s, 13.0, false, 2, WHITE);
        }
    }
    fn tick(&mut self) -> bool {
        weather_on()
    }
}
