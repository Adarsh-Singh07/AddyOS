//! Section "cards" of the C# parity port (see PARITY-GAPS.md). Owned by one thread: only that thread edits this file
//! and files under src/sec/cards/. Hooks are called from src/ext.rs; keep their signatures.
use crate::ext::*;
use crate::gfx::{argb, with_alpha, Gfx};
use windows::Win32::Foundation::*;
use windows::Win32::UI::WindowsAndMessaging::*;

mod apps;
mod info;
mod system;
mod tools;

pub type Rf = (f32, f32, f32, f32);

// Apple system colours (dark appearance; the island is always black).
pub const WHITE: u32 = 0xFFFFFFFF;
pub const SECONDARY: u32 = 0xA0FFFFFF;
pub const TRACK: u32 = 0x2DFFFFFF;
pub const BUTTON: u32 = 0x30FFFFFF;
pub const BLUE: u32 = 0xFF0A84FF;
pub const GREEN: u32 = 0xFF30D158;
pub const RED: u32 = 0xFFFF453A;
pub const ORANGE: u32 = 0xFFFF9F0A;
pub const YELLOW: u32 = 0xFFFFD60A;
pub const PINK: u32 = 0xFFFF375F;
pub const TEAL: u32 = 0xFF64D2FF;
pub const INDIGO: u32 = 0xFF7D7AFF;

/// Drawing helpers for one card: `s` = DPI scale; hit rectangles are collected for click().
pub struct Ui<'a> {
    pub g: &'a mut Gfx,
    pub r: Rf,
    pub s: f32,
}
impl Ui<'_> {
    pub fn text(&mut self, t: &str, x: f32, y: f32, w: f32, h: f32, pt: f32, bold: bool, align: i32, c: u32) {
        self.g.text(t, x, y, w, h, pt * self.s, bold, align, true, false, c);
    }
    pub fn wrap(&mut self, t: &str, x: f32, y: f32, w: f32, h: f32, pt: f32, bold: bool, c: u32) {
        self.g.text(t, x, y, w, h, pt * self.s, bold, 0, false, true, c);
    }
    /// Content margin (C#: 18 px, tighter on small tiles).
    pub fn pad(&self) -> f32 {
        if self.r.2 < 220.0 * self.s { 12.0 * self.s } else { 18.0 * self.s }
    }
    pub fn left(&self) -> f32 {
        self.r.0 + self.pad()
    }
    pub fn inner(&self) -> f32 {
        self.r.2 - 2.0 * self.pad()
    }
    pub fn right(&self) -> f32 {
        self.r.0 + self.r.2 - self.pad()
    }
    /// Widget header: tinted dot and title on the content margin.
    pub fn header(&mut self, title: &str, tint: u32) {
        let (s, x, y) = (self.s, self.left(), self.r.1 + 6.0 * self.s);
        self.g.fill_round(x + 2.0 * s, y + 4.0 * s, 10.0 * s, 10.0 * s, 3.0 * s, tint);
        let w = self.inner() - 18.0 * s;
        self.text(title, x + 18.0 * s, y, w, 18.0 * s, 12.0, true, 0, tint);
    }
    pub fn bar(&mut self, x: f32, y: f32, w: f32, h: f32, fraction: f32, c: u32) {
        self.g.fill_round(x, y, w, h, h / 2.0, TRACK);
        let fw = w * fraction.clamp(0.0, 1.0);
        if fw >= h {
            self.g.fill_round(x, y, fw, h, h / 2.0, c);
        }
    }
    pub fn ring(&mut self, cx: f32, cy: f32, rad: f32, wd: f32, fraction: f32, c: u32) {
        self.g.stroke_circle(cx, cy, rad, wd, with_alpha(c, 0.22));
        if fraction > 0.003 {
            self.g.arc(cx, cy, rad, -90.0, 360.0 * fraction.min(0.9999), wd, c);
        }
    }
    /// Capsule button; remembers its rectangle with `id`.
    pub fn button(&mut self, hits: &mut Hits, id: u32, x: f32, y: f32, w: f32, h: f32, label: &str, primary: bool) {
        let fill = if primary { argb(255, 10, 132, 255) } else { BUTTON };
        self.g.fill_round(x, y, w, h, h / 2.0, fill);
        self.text(label, x, y, w, h, 11.0, false, 1, WHITE);
        hits.add(id, (x, y, w, h));
    }
}

#[derive(Default)]
pub struct Hits(Vec<(u32, Rf)>);
impl Hits {
    pub fn clear(&mut self) {
        self.0.clear();
    }
    pub fn add(&mut self, id: u32, r: Rf) {
        self.0.push((id, r));
    }
    pub fn at(&self, x: f32, y: f32) -> Option<(u32, Rf)> {
        self.0.iter().rev().find(|(_, r)| x >= r.0 && y >= r.1 && x < r.0 + r.2 && y < r.1 + r.3).copied()
    }
}

pub fn on(key: &str) -> bool {
    crate::app().cfg.ob(key, true)
}
pub fn testing() -> bool {
    std::env::args().any(|a| a == "--test")
}
/// The C# dock's data folder (%APPDATA%\MacDock): shared files keep the same names and formats.
pub fn share_dir() -> std::path::PathBuf {
    std::path::PathBuf::from(std::env::var("APPDATA").unwrap_or_default()).join("MacDock")
}
/// Write a shared file; test runs never write the user's data.
pub fn share_write(name: &str, text: &str) {
    if testing() {
        return;
    }
    let d = share_dir();
    let _ = std::fs::create_dir_all(&d);
    let tmp = d.join(format!("{name}.tmp"));
    if std::fs::write(&tmp, text).is_ok() {
        if let Err(e) = std::fs::rename(&tmp, d.join(name)) {
            crate::util::log(&format!("cards: save {name}: {e}"));
        }
    }
}
pub fn share_read(name: &str) -> String {
    std::fs::read_to_string(share_dir().join(name)).map(|t| t.trim_start_matches('\u{feff}').to_string()).unwrap_or_default()
}

/// Local date and time.
pub fn now() -> windows::Win32::Foundation::SYSTEMTIME {
    unsafe { windows::Win32::System::SystemInformation::GetLocalTime() }
}
/// Days since 1970-01-01 of a calendar date (proleptic Gregorian).
pub fn days(y: i32, m: u32, d: u32) -> i64 {
    let y = (if m <= 2 { y - 1 } else { y }) as i64;
    let era = y.div_euclid(400);
    let yoe = y - era * 400;
    let mp = ((m + 9) % 12) as i64;
    let doy = (153 * mp + 2) / 5 + d as i64 - 1;
    era * 146097 + yoe * 365 + yoe / 4 - yoe / 100 + doy - 719468
}
pub fn date(z: i64) -> (i32, u32, u32) {
    let z = z + 719468;
    let era = z.div_euclid(146097);
    let doe = z - era * 146097;
    let yoe = (doe - doe / 1460 + doe / 36524 - doe / 146096) / 365;
    let doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    let mp = (5 * doy + 2) / 153;
    let d = (doy - (153 * mp + 2) / 5 + 1) as u32;
    let m = (if mp < 10 { mp + 3 } else { mp - 9 }) as u32;
    ((yoe + era * 400 + i64::from(m <= 2)) as i32, m, d)
}

/// (card id, settings key, label, sub, default on)
const SWITCHES: &[(&str, &str, &str, &str, bool)] = &[
    ("storage", "island-card-storage", "Storage card", "Drives and free space", true),
    ("launcher", "island-launcher", "Shortcuts card", "Pinned apps and recent files", true),
    ("controls", "island-controls", "Controls card", "Wi-Fi, Bluetooth, brightness and volume", true),
    ("aiapps", "island-aiapps", "AI apps card", "Your AI assistants", true),
    ("screentime", "screentime-on", "Screen Time", "Counts app use on this PC only", true),
    ("notifications", "island-card-notifications", "Notifications card", "Recent notifications with quick look", true),
    ("battery", "island-card-battery", "Battery card", "Charge and power state", true),
    ("system", "island-card-system", "System card", "Processor, memory and disk", true),
    ("network", "island-card-network", "Network card", "Download and upload speed", true),
    ("month", "island-card-month", "Calendar card", "This month", true),
    ("sun", "island-card-sun", "Sunrise and sunset card", "Calculated on this PC", true),
    ("moonphase", "island-card-moonphase", "Moon card", "Phase of the moon", true),
    ("calc", "island-calc", "Calculator card", "Sums and unit conversion", true),
    ("converter", "island-card-converter", "Unit converter card", "km, kg, temperature, litres", true),
    ("clipboard", "island-clipboard", "Clipboard card", "Recent copied text, kept in memory", true),
    ("pomodoro", "island-pomodoro", "Focus timer card", "Focus and break sessions", true),
    ("weather", "island-weather", "Weather card", "Needs weather from the internet", true),
    ("progress", "island-card-progress", "Time progress card", "Day, week and year", true),
    ("countdown", "island-card-countdown", "Countdown card", "Days until a date", true),
    ("quote", "island-card-quote", "Daily quote card", "Built-in list", true),
    ("word", "island-card-word", "Word of the day card", "Built-in list", true),
    ("tips", "island-card-tips", "Tips card", "Island tips", true),
];

/// Called once after the dock is shown (UI thread). Start workers here.
pub fn start() {
    if on("screentime-on") {
        system::screentime_start();
    }
    if on("island-clipboard") {
        tools::clipboard_start();
    }
    if std::env::var_os("MACDOCK_CARDS_PREVIEW").is_some() {
        preview_open();
    }
}
/// Settings rows this section adds to Settings page `page` (0 General, 1 Dock, 2 Menu Bar, 3 Island, 4 Appearance).
pub fn settings_rows(page: u32) -> Vec<Row> {
    if page != 3 {
        return vec![];
    }
    let mut v = vec![Row::Header("Smart Stack cards")];
    for &(_, key, label, sub, def) in SWITCHES {
        v.push(Row::Toggle { label, sub, key, def });
    }
    v.push(Row::Toggle { label: "Storage categories", sub: "Measures the system drive in the background", key: "island-storage-categories", def: true });
    v.push(Row::Toggle { label: "Keep pinned clips", sub: "Pinned text stays after a restart", key: "island-clippins", def: true });
    v.push(Row::Toggle { label: "Weather from the internet", sub: "Asks open-meteo.com; off by default", key: "island-weather-online", def: false });
    v.push(Row::Pick { label: "Default AI assistant", key: "ai-default" });
    v.push(Row::Pick { label: "Focus length", key: "island-pomo-focus" });
    v.push(Row::Pick { label: "Break length", key: "island-pomo-break" });
    v.push(Row::Button { label: "Edit countdown dates", id: "cards-countdown" });
    v
}
/// Choices for a Settings picker key this section owns ("" / empty when not ours).
pub fn pick_opts(key: &str) -> &'static [(&'static str, &'static str)] {
    match key {
        "ai-default" => apps::AI_OPTS,
        "island-pomo-focus" => &[("15", "15 min"), ("25", "25 min"), ("30", "30 min"), ("45", "45 min"), ("50", "50 min"), ("60", "60 min")],
        "island-pomo-break" => &[("5", "5 min"), ("10", "10 min"), ("15", "15 min")],
        _ => &[],
    }
}
pub fn pick_default(key: &str) -> &'static str {
    match key {
        "ai-default" => "claude",
        "island-pomo-focus" => "25",
        "island-pomo-break" => "5",
        _ => "",
    }
}
/// A Settings option changed (any key; ignore keys that are not ours).
pub fn option_changed(key: &str) {
    match key {
        "screentime-on" if on(key) => system::screentime_start(),
        "island-clipboard" if on(key) => tools::clipboard_start(),
        _ => {}
    }
}
/// A Settings button with id `id` from settings_rows was pressed (ignore ids that are not ours).
pub fn button(id: &str) {
    if id == "cards-countdown" {
        info::countdown_edit();
    }
}

/// Island cards (Smart Stack tiles) this section provides, in the C# order.
pub fn cards() -> Vec<Box<dyn Card>> {
    SWITCHES.iter().filter(|(_, key, ..)| on(key)).filter_map(|(id, ..)| make(id)).collect()
}

fn make(id: &str) -> Option<Box<dyn Card>> {
    system::make(id).or_else(|| apps::make(id)).or_else(|| info::make(id)).or_else(|| tools::make(id))
}

// ---------- preview window (env MACDOCK_CARDS_PREVIEW): every card in a grid, for checking without the stack ----------

struct Preview {
    cards: Vec<(Box<dyn Card>, TileSize, Rf)>,
    w: i32,
    h: i32,
    x: i32,
    y: i32,
}
thread_local!(static PREVIEW: std::cell::RefCell<Option<Preview>> = const { std::cell::RefCell::new(None) });

fn preview_open() {
    let s = crate::sys::dpi_scale();
    let scr = crate::sys::screen_rect();
    let (cw, ch, gap) = (360.0 * s, 110.0 * s, 8.0 * s);
    let cols = (((scr.right - scr.left) as f32 - gap) / (cw + gap)).floor().clamp(1.0, 5.0) as usize;
    let want = std::env::var("MACDOCK_CARDS_PREVIEW").unwrap_or_default();
    let mut y = vec![gap; cols];
    let mut out = vec![];
    for c in cards() {
        let large = c.sizes().contains(&TileSize::Large) && want != "medium";
        let size = if large { TileSize::Large } else { TileSize::Medium };
        let h = if large { ch * 2.0 + gap } else { ch };
        let col = (0..cols).min_by(|&a, &b| y[a].total_cmp(&y[b])).unwrap_or(0);
        out.push((c, size, (gap + col as f32 * (cw + gap), y[col], cw, h)));
        y[col] += h + gap;
    }
    let w = (gap + cols as f32 * (cw + gap)) as i32;
    let h = y.iter().cloned().fold(0.0, f32::max) as i32;
    let hwnd = crate::win::create(ID_CARDS, true, true, true, false, scr.left + 20, scr.top + 40, w, h);
    PREVIEW.with(|p| *p.borrow_mut() = Some(Preview { cards: out, w, h, x: scr.left + 20, y: scr.top + 40 }));
    preview_draw(hwnd);
    crate::win::show_noactivate(hwnd);
    unsafe {
        SetTimer(Some(hwnd), 1000 + 200, 1000, None);
    }
}

fn preview_draw(h: HWND) {
    let ctx = CardCtx { dark: true, s: crate::sys::dpi_scale(), accent: crate::gfx::accent() };
    PREVIEW.with(|p| {
        let mut p = p.borrow_mut();
        let Some(p) = p.as_mut() else { return };
        let Some(mut g) = Gfx::new(p.w, p.h) else { return };
        g.clear(0xE6101012);
        for (c, size, r) in p.cards.iter_mut() {
            g.fill_round(r.0, r.1, r.2, r.3, 18.0 * ctx.s, 0xFF000000);
            c.draw(&mut g, *r, *size, &ctx);
        }
        g.present_layered(h, p.x, p.y, 255);
    });
}

/// Window procedure for windows this section creates with ids in its range (see ext.rs).
pub unsafe fn proc(h: HWND, m: u32, wp: WPARAM, lp: LPARAM, _id: isize) -> LRESULT {
    match m {
        WM_TIMER => {
            PREVIEW.with(|p| {
                if let Some(p) = p.borrow_mut().as_mut() {
                    for (c, ..) in p.cards.iter_mut() {
                        c.tick();
                    }
                }
            });
            preview_draw(h);
            LRESULT(0)
        }
        WM_LBUTTONUP => {
            let (x, y) = crate::win::lparam_xy(lp);
            let (x, y) = (x as f32, y as f32);
            PREVIEW.with(|p| {
                if let Some(p) = p.borrow_mut().as_mut() {
                    for (c, size, r) in p.cards.iter_mut() {
                        if x >= r.0 && y >= r.1 && x < r.0 + r.2 && y < r.1 + r.3 {
                            c.click(x, y, *r, *size);
                        }
                    }
                }
            });
            preview_draw(h);
            LRESULT(0)
        }
        _ => DefWindowProcW(h, m, wp, lp),
    }
}
