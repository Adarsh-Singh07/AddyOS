//! Notifications with quick look (C# IslandNotifs), calendar month, sun, moon, time progress, countdown, quote,
//! word, tips and unit converter cards (IslandStackCards / IslandStackCards2).
use super::*;

pub fn make(id: &str) -> Option<Box<dyn Card>> {
    Some(match id {
        "notifications" => Box::new(Notices { hits: Hits::default(), open: None, gone: crate::notify::load_dismissed() }),
        "month" => Box::new(Plain("month", "Calendar", month)),
        "sun" => Box::new(Plain("sun", "Sunrise and sunset", sun)),
        "moonphase" => Box::new(Plain("moonphase", "Moon", moon)),
        "progress" => Box::new(Plain("progress", "Time progress", progress)),
        "countdown" => Box::new(Countdown(Hits::default())),
        "quote" => Box::new(Plain("quote", "Daily quote", quote)),
        "word" => Box::new(Plain("word", "Word of the day", word)),
        "tips" => Box::new(Tips { hits: Hits::default(), skip: 0 }),
        "converter" => Box::new(Converter { hits: Hits::default(), kind: 0, value: 1, back: false }),
        _ => return None,
    })
}

/// A card with nothing to click.
struct Plain(&'static str, &'static str, fn(&mut Ui));
impl Card for Plain {
    fn id(&self) -> &'static str {
        self.0
    }
    fn title(&self) -> String {
        self.1.into()
    }
    fn draw(&mut self, g: &mut Gfx, r: Rf, _size: TileSize, ctx: &CardCtx) {
        (self.2)(&mut Ui { g, r, s: ctx.s })
    }
}

// ---------- notifications ----------

struct Notices {
    hits: Hits,
    open: Option<i64>, // quick look
    gone: std::collections::HashSet<i64>,
}
impl Notices {
    fn list(&self) -> Vec<crate::notify::Note> {
        crate::app().notes.recent().into_iter().filter(|n| !self.gone.contains(&n.id)).collect()
    }
    fn dismiss(&mut self, ids: &[i64]) {
        self.gone.extend(ids);
        if !testing() {
            crate::notify::save_dismissed(&self.gone);
        }
    }
}
impl Card for Notices {
    fn id(&self) -> &'static str {
        "notifications"
    }
    fn title(&self) -> String {
        "Notifications".into()
    }
    fn sizes(&self) -> &'static [TileSize] {
        &[TileSize::Medium, TileSize::Large]
    }
    fn draw(&mut self, g: &mut Gfx, r: Rf, size: TileSize, ctx: &CardCtx) {
        let list = self.list();
        self.hits.clear();
        let mut u = Ui { g, r, s: ctx.s };
        let s = ctx.s;
        u.header("Notifications", RED);
        let (x, w) = (u.left(), u.inner());
        if let Some(n) = self.open.and_then(|id| list.iter().find(|n| n.id == id)) {
            let by = r.1 + r.3 - 28.0 * s;
            u.text(&n.app, x, r.1 + 26.0 * s, w, 14.0 * s, 10.0, false, 0, SECONDARY);
            u.text(&n.title, x, r.1 + 40.0 * s, w, 18.0 * s, 13.0, true, 0, WHITE);
            if by - r.1 - 62.0 * s > 8.0 * s {
                u.wrap(&n.body, x, r.1 + 60.0 * s, w, by - r.1 - 62.0 * s, 12.0, false, WHITE);
            }
            u.button(&mut self.hits, 1, u.right() - 60.0 * s, r.1 + 5.0 * s, 60.0 * s, 20.0 * s, "Back", false);
            u.button(&mut self.hits, 2, x, by, 62.0 * s, 22.0 * s, "Open", true);
            u.button(&mut self.hits, 3, x + 68.0 * s, by, 62.0 * s, 22.0 * s, "Clear", false);
            return;
        }
        self.open = None;
        if list.is_empty() {
            u.text("No new notifications", x, r.1 + 40.0 * s, w, 20.0 * s, 12.0, false, 0, SECONDARY);
            return;
        }
        u.button(&mut self.hits, 4, u.right() - 70.0 * s, r.1 + 5.0 * s, 70.0 * s, 20.0 * s, "Clear all", false);
        let row = 33.0 * s;
        let n = (((r.3 - 30.0 * s) / row) as usize).max(1).min(if size == TileSize::Large { 6 } else { 2 });
        for (i, note) in list.iter().take(n).enumerate() {
            let y = r.1 + 28.0 * s + i as f32 * row;
            super::apps::icon(&mut u, "", &note.app, x, y + 5.0 * s, 22.0 * s, RED);
            let tx = x + 30.0 * s;
            u.text(&note.title, tx, y, w - 30.0 * s, 16.0 * s, 12.0, true, 0, WHITE);
            let line = if note.body.is_empty() { &note.app } else { &note.body };
            u.text(line, tx, y + 15.0 * s, w - 30.0 * s, 16.0 * s, 11.0, false, 0, SECONDARY);
            self.hits.add(100 + i as u32, (x, y, w, row));
        }
    }
    fn click(&mut self, x: f32, y: f32, _r: Rf, _size: TileSize) -> bool {
        let Some((id, _)) = self.hits.at(x, y) else { return false };
        let list = self.list();
        let cur = self.open.and_then(|i| list.iter().find(|n| n.id == i));
        match id {
            1 => self.open = None,
            2 => {
                if let Some(n) = cur {
                    if !n.launch.is_empty() {
                        crate::sys::shell_open(&n.launch);
                    } else if !n.app_id.contains('\\') {
                        crate::sys::shell_open(&format!("shell:AppsFolder\\{}", n.app_id));
                    }
                }
                self.open = None;
            }
            3 => {
                if let Some(i) = self.open.take() {
                    self.dismiss(&[i]);
                }
            }
            4 => self.dismiss(&list.iter().map(|n| n.id).collect::<Vec<_>>()),
            i => self.open = list.get(i as usize - 100).map(|n| n.id),
        }
        true
    }
    fn tick(&mut self) -> bool {
        true
    }
}

// ---------- dates and sky ----------

const MONTHS: [&str; 12] = ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];
const WEEK: [&str; 7] = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"];

fn today() -> (i64, i32, u32, u32) {
    let n = now();
    (days(n.wYear as i32, n.wMonth as u32, n.wDay as u32), n.wYear as i32, n.wMonth as u32, n.wDay as u32)
}
/// 0 = Sunday.
fn weekday(z: i64) -> i64 {
    (z + 4).rem_euclid(7)
}
/// The user's first day of the week, 0 = Sunday (registry iFirstDayOfWeek: 0 = Monday).
fn first_weekday() -> i64 {
    use windows::Win32::System::Registry::*;
    let mut v = [0u16; 8];
    let mut n = 16u32;
    let (key, name) = (crate::util::wide("Control Panel\\International"), crate::util::wide("iFirstDayOfWeek"));
    let ok = unsafe { RegGetValueW(HKEY_CURRENT_USER, crate::util::pw(&key), crate::util::pw(&name), RRF_RT_REG_SZ, None, Some(v.as_mut_ptr() as _), Some(&mut n)) };
    if ok.0 != 0 {
        return 0;
    }
    crate::util::from_wide(&v).parse::<i64>().map(|d| (d + 1) % 7).unwrap_or(0)
}

fn month(u: &mut Ui) {
    let (z, y, m, d) = today();
    let (r, s) = (u.r, u.s);
    u.header(MONTHS[m as usize - 1], RED);
    let x = u.left();
    u.text(&d.to_string(), x, r.1 + 28.0 * s, 80.0 * s, 34.0 * s, 28.0, true, 0, WHITE);
    u.text(WEEK[weekday(z) as usize], x, r.1 + 64.0 * s, 80.0 * s, 18.0 * s, 11.0, false, 0, SECONDARY);
    let first = days(y, m, 1);
    let next = if m == 12 { days(y + 1, 1, 1) } else { days(y, m + 1, 1) };
    let (start, len) = (first_weekday(), next - first);
    let lead = (weekday(first) - start + 7) % 7;
    let weeks = (lead + len + 6) / 7;
    let x0 = x + 86.0 * s;
    let cw = (u.right() - x0) / 7.0;
    let (rh, y0) = (82.0 * s / (weeks + 1) as f32, r.1 + 5.0 * s);
    for i in 0..7 {
        u.text(&WEEK[((start + i) % 7) as usize][..1], x0 + i as f32 * cw - 4.0, y0, cw + 8.0, rh, 9.5, false, 1, SECONDARY);
    }
    for day in 1..=len {
        let at = lead + day - 1;
        let (px, py) = (x0 + (at % 7) as f32 * cw, y0 + (at / 7 + 1) as f32 * rh);
        if day == d as i64 {
            u.g.fill_circle(px + cw / 2.0, py + rh / 2.0, rh / 2.0 + 1.0, RED);
        }
        u.text(&day.to_string(), px - 4.0, py, cw + 8.0, rh + 1.0, 9.5, false, 1, WHITE);
    }
}

const MOON_MONTH: f64 = 29.530588853;

fn moon(u: &mut Ui) {
    let secs = std::time::SystemTime::now().duration_since(std::time::UNIX_EPOCH).map(|d| d.as_secs_f64()).unwrap_or(0.0);
    // new moon of 6 January 2000, 18:14 UTC
    let age = ((secs - 947_182_440.0) / 86400.0).rem_euclid(MOON_MONTH);
    let phase = age / MOON_MONTH;
    let (r, s) = (u.r, u.s);
    u.header("Moon", INDIGO);
    let (d, x, y) = (54.0 * s, u.left() + 2.0 * s, r.1 + 30.0 * s);
    let (rad, cx, cy) = (d / 2.0, x + d / 2.0, y + d / 2.0);
    u.g.fill_circle(cx, cy, rad, 0x34FFFFFF);
    let k = (std::f64::consts::TAU * phase).cos() as f32;
    let side = if phase < 0.5 { 1.0 } else { -1.0 };
    let angle = |i: i32| std::f32::consts::PI * i as f32 / 32.0 - std::f32::consts::FRAC_PI_2;
    let mut pts: Vec<(f32, f32)> = (0..=32).map(|i| (cx + side * rad * angle(i).cos(), cy + rad * angle(i).sin())).collect();
    pts.extend((0..=32).rev().map(|i| (cx + side * k * rad * angle(i).cos(), cy + rad * angle(i).sin())));
    u.g.fill_poly(&pts, 0xFFEBE8DA);
    let names = ["New moon", "Waxing crescent", "First quarter", "Waxing gibbous", "Full moon", "Waning gibbous", "Last quarter", "Waning crescent"];
    let tx = x + d + 14.0 * s;
    let tw = u.right() - tx;
    u.text(names[(phase * 8.0 + 0.5).floor() as usize % 8], tx, y + 2.0 * s, tw, 18.0 * s, 13.0, true, 0, WHITE);
    u.text(&format!("{:.0}% lit", (1.0 - k) * 50.0), tx, y + 20.0 * s, tw, 17.0 * s, 11.0, false, 0, SECONDARY);
    let full = (MOON_MONTH / 2.0 - age).rem_euclid(MOON_MONTH);
    let line = if !(1.0..=MOON_MONTH - 1.0).contains(&full) { "Full moon now".to_string() } else { format!("Full moon in {full:.0} days") };
    u.text(&line, tx, y + 37.0 * s, tw, 17.0 * s, 11.0, false, 0, SECONDARY);
}

/// Minutes to add to local time to get UTC.
fn utc_bias() -> f64 {
    use windows::Win32::System::SystemInformation::{GetLocalTime, GetSystemTime};
    let (l, g) = unsafe { (GetLocalTime(), GetSystemTime()) };
    let m = |t: windows::Win32::Foundation::SYSTEMTIME| days(t.wYear as i32, t.wMonth as u32, t.wDay as u32) * 1440 + t.wHour as i64 * 60 + t.wMinute as i64;
    (m(g) - m(l)) as f64
}

/// NOAA's sunrise equation: (rise, set) in local minutes after midnight; None in polar day or night.
fn sun_times(day_of_year: i64, lat: f64, lon: f64, bias: f64) -> Option<(f64, f64)> {
    let rad = std::f64::consts::PI / 180.0;
    let g = 2.0 * std::f64::consts::PI / 365.0 * (day_of_year - 1) as f64;
    let eq = 229.18 * (0.000075 + 0.001868 * g.cos() - 0.032077 * g.sin() - 0.014615 * (2.0 * g).cos() - 0.040849 * (2.0 * g).sin());
    let dec = 0.006918 - 0.399912 * g.cos() + 0.070257 * g.sin() - 0.006758 * (2.0 * g).cos() + 0.000907 * (2.0 * g).sin() - 0.002697 * (3.0 * g).cos() + 0.00148 * (3.0 * g).sin();
    let h = (90.833 * rad).cos() / ((lat * rad).cos() * dec.cos()) - (lat * rad).tan() * dec.tan();
    if !(-1.0..=1.0).contains(&h) {
        return None;
    }
    let ha = h.acos() / rad;
    Some((720.0 - 4.0 * (lon + ha) - eq - bias, 720.0 - 4.0 * (lon - ha) - eq - bias))
}

fn clock(min: f64) -> String {
    let m = (min.round() as i64).rem_euclid(1440);
    format!("{:02}:{:02}", m / 60, m % 60)
}

fn sun(u: &mut Ui) {
    let (z, y, ..) = today();
    let n = now();
    // The weather location when there is one; otherwise a rough guess from the time zone, labelled as such.
    let place = super::tools::weather_place();
    let bias = utc_bias();
    let (lat, lon) = place.unwrap_or((28.0, -bias / 4.0));
    let t = sun_times(z - days(y, 1, 1) + 1, lat, lon, bias);
    let (r, s) = (u.r, u.s);
    u.header(if place.is_some() { "Sunrise and sunset" } else { "Sunrise and sunset (approximate)" }, ORANGE);
    let (x, w) = (u.left(), u.inner());
    let Some((rise, set)) = t else {
        u.text("No sunrise or sunset today", x, r.1 + 36.0 * s, w, 20.0 * s, 12.0, false, 0, SECONDARY);
        return;
    };
    u.text(&clock(rise), x, r.1 + 27.0 * s, w / 2.0, 32.0 * s, 24.0, true, 0, WHITE);
    u.text(&clock(set), x + w / 2.0, r.1 + 27.0 * s, w / 2.0, 32.0 * s, 24.0, true, 2, WHITE);
    let at = n.wHour as f64 * 60.0 + n.wMinute as f64;
    u.bar(x, r.1 + 64.0 * s, w, 5.0 * s, ((at - rise) / (set - rise)) as f32, YELLOW);
    let len = (set - rise).round() as i64;
    u.text("Sunrise", x, r.1 + 71.0 * s, 60.0 * s, 17.0 * s, 10.5, false, 0, SECONDARY);
    u.text(&format!("{} h {} min of daylight", len / 60, len % 60), x + 56.0 * s, r.1 + 71.0 * s, w - 112.0 * s, 17.0 * s, 10.5, false, 1, SECONDARY);
    u.text("Sunset", u.right() - 60.0 * s, r.1 + 71.0 * s, 60.0 * s, 17.0 * s, 10.5, false, 2, SECONDARY);
}

fn progress(u: &mut Ui) {
    let (z, y, ..) = today();
    let n = now();
    let day = (n.wHour as f32 * 3600.0 + n.wMinute as f32 * 60.0 + n.wSecond as f32) / 86400.0;
    let week = ((weekday(z) - first_weekday() + 7) % 7) as f32;
    let year = (days(y + 1, 1, 1) - days(y, 1, 1)) as f32;
    let (r, s) = (u.r, u.s);
    u.header("Time progress", ORANGE);
    let rows = [("Today".to_string(), day, ORANGE), ("Week".to_string(), (week + day) / 7.0, GREEN), (y.to_string(), ((z - days(y, 1, 1)) as f32 + day) / year, BLUE)];
    let x = u.left();
    for (i, (name, v, c)) in rows.iter().enumerate() {
        let py = r.1 + 29.0 * s + i as f32 * 19.0 * s;
        u.text(name, x, py, 52.0 * s, 18.0 * s, 11.0, false, 0, WHITE);
        let bx = x + 56.0 * s;
        u.bar(bx, py + 6.0 * s, u.right() - 44.0 * s - bx, 6.0 * s, *v, *c);
        u.text(&format!("{}%", (v * 100.0) as i32), u.right() - 40.0 * s, py, 40.0 * s, 18.0 * s, 11.0, false, 2, SECONDARY);
    }
}

// ---------- countdown ----------

const COUNTDOWN: &str = "island-countdown.txt";

/// The first dated line of the file ("yyyy-MM-dd title"), or New Year.
fn countdown_get(year: i32) -> (i64, String) {
    for line in share_read(COUNTDOWN).lines() {
        let l = line.trim();
        let Some(d) = l.get(..10) else { continue };
        let p: Vec<&str> = d.split('-').collect();
        if p.len() == 3 {
            if let (Ok(y), Ok(m), Ok(dd)) = (p[0].parse::<i32>(), p[1].parse::<u32>(), p[2].parse::<u32>()) {
                if (1..=12).contains(&m) && (1..=31).contains(&dd) {
                    return (days(y, m, dd), l[10..].trim().to_string());
                }
            }
        }
    }
    (days(year + 1, 1, 1), "New Year".into())
}

pub fn countdown_edit() {
    let p = share_dir().join(COUNTDOWN);
    if !p.exists() {
        share_write(COUNTDOWN, &format!("{}-01-01 New Year\r\n", now().wYear + 1));
    }
    if p.exists() {
        crate::sys::run_cmd("notepad.exe", &format!("\"{}\"", p.display()));
    }
}

struct Countdown(Hits);
impl Card for Countdown {
    fn id(&self) -> &'static str {
        "countdown"
    }
    fn title(&self) -> String {
        "Countdown".into()
    }
    fn draw(&mut self, g: &mut Gfx, r: Rf, _size: TileSize, ctx: &CardCtx) {
        let (z, y, ..) = today();
        let (date, title) = countdown_get(y);
        let n = date - z;
        self.0.clear();
        let mut u = Ui { g, r, s: ctx.s };
        let s = ctx.s;
        u.header("Countdown", PINK);
        u.button(&mut self.0, 1, u.right() - 52.0 * s, r.1 + 5.0 * s, 52.0 * s, 22.0 * s, "Edit", false);
        let (x, w) = (u.left(), u.inner());
        u.text(&n.abs().to_string(), x, r.1 + 30.0 * s, w, 34.0 * s, 28.0, true, 0, WHITE);
        let lead = match (n, n.abs() == 1) {
            (0, _) => "Today: ",
            (1.., true) => "day until ",
            (1.., false) => "days until ",
            (_, true) => "day since ",
            _ => "days since ",
        };
        u.text(&format!("{lead}{title}"), x, r.1 + 64.0 * s, w, 18.0 * s, 12.0, false, 0, WHITE);
    }
    fn click(&mut self, x: f32, y: f32, _r: Rf, _size: TileSize) -> bool {
        let hit = self.0.at(x, y).is_some();
        if hit {
            countdown_edit();
        }
        hit
    }
}

// ---------- built-in lists ----------

const QUOTES: &[(&str, &str)] = &[
    ("Well begun is half done.", "Aristotle"), ("The only true wisdom is in knowing you know nothing.", "Socrates"),
    ("A journey of a thousand miles begins with a single step.", "Lao Tzu"), ("It does not matter how slowly you go as long as you do not stop.", "Confucius"),
    ("Luck is what happens when preparation meets opportunity.", "Seneca"), ("You have power over your mind, not outside events.", "Marcus Aurelius"),
    ("No man was ever wise by chance.", "Seneca"), ("Simplicity is the ultimate sophistication.", "Leonardo da Vinci"),
    ("Energy and persistence conquer all things.", "Benjamin Franklin"), ("What we think, we become.", "Buddhist saying"),
    ("Fortune favours the bold.", "Latin proverb"), ("Little strokes fell great oaks.", "Benjamin Franklin"),
];
const WORDS: &[(&str, &str, &str)] = &[
    ("Serendipity", "A happy discovery made by chance.", "noun"), ("Ephemeral", "Lasting a very short time.", "adjective"),
    ("Quintessential", "The most typical example of a quality.", "adjective"), ("Eloquent", "Fluent and persuasive in speech.", "adjective"),
    ("Candour", "Honesty and openness.", "noun"), ("Diligent", "Careful and hard-working.", "adjective"), ("Zenith", "The highest point.", "noun"),
];
const TIPS: &[(&str, &str)] = &[
    ("Swipe the Smart Stack", "Use the wheel, a two-finger swipe, a drag or the dots."),
    ("Reorder your cards", "Settings > Island Widgets > Smart Stack card order."),
    ("Smart Rotate", "Turn it on below the card order to show the most relevant card first."),
    ("Quick note", "Ctrl+Alt+N opens a note unless you changed the shortcut."),
    ("Quick calculator", "Ctrl+Alt+C opens the calculator unless you changed the shortcut."),
    ("Hide what you don't use", "Each card has its own switch in the card order list."),
];

fn day_of_year() -> usize {
    let (z, y, ..) = today();
    (z - days(y, 1, 1) + 1) as usize
}
fn quote(u: &mut Ui) {
    let q = QUOTES[day_of_year() % QUOTES.len()];
    let (r, s, x, w) = (u.r, u.s, u.left(), u.inner());
    u.header("Daily quote", INDIGO);
    u.wrap(q.0, x, r.1 + 28.0 * s, w, 42.0 * s, 13.0, true, WHITE);
    u.text(q.1, x, r.1 + 73.0 * s, w, 17.0 * s, 11.0, false, 0, SECONDARY);
}
fn word(u: &mut Ui) {
    let q = WORDS[day_of_year() % WORDS.len()];
    let (r, s, x, w) = (u.r, u.s, u.left(), u.inner());
    u.header("Word of the day", TEAL);
    u.text(q.0, x, r.1 + 29.0 * s, w, 20.0 * s, 13.0, true, 0, WHITE);
    u.text(q.1, x, r.1 + 50.0 * s, w, 18.0 * s, 12.0, false, 0, WHITE);
    u.text(q.2, x, r.1 + 69.0 * s, w, 18.0 * s, 11.0, false, 0, SECONDARY);
}

struct Tips {
    hits: Hits,
    skip: usize,
}
impl Card for Tips {
    fn id(&self) -> &'static str {
        "tips"
    }
    fn title(&self) -> String {
        "Tips".into()
    }
    fn draw(&mut self, g: &mut Gfx, r: Rf, _size: TileSize, ctx: &CardCtx) {
        let t = TIPS[(day_of_year() + self.skip) % TIPS.len()];
        self.hits.clear();
        let mut u = Ui { g, r, s: ctx.s };
        let s = ctx.s;
        u.header("Tips", YELLOW);
        u.button(&mut self.hits, 1, u.right() - 52.0 * s, r.1 + 5.0 * s, 52.0 * s, 22.0 * s, "Next", false);
        let (x, w) = (u.left(), u.inner());
        u.text(t.0, x, r.1 + 29.0 * s, w, 20.0 * s, 13.0, true, 0, WHITE);
        u.wrap(t.1, x, r.1 + 50.0 * s, w, r.3 - 52.0 * s, 12.0, false, WHITE);
    }
    fn click(&mut self, x: f32, y: f32, _r: Rf, _size: TileSize) -> bool {
        let hit = self.hits.at(x, y).is_some();
        if hit {
            self.skip += 1;
        }
        hit
    }
}

// ---------- unit converter ----------

struct Converter {
    hits: Hits,
    kind: usize,
    value: i32,
    back: bool,
}
impl Card for Converter {
    fn id(&self) -> &'static str {
        "converter"
    }
    fn title(&self) -> String {
        "Unit converter".into()
    }
    fn draw(&mut self, g: &mut Gfx, r: Rf, _size: TileSize, ctx: &CardCtx) {
        let units = [["km", "mi"], ["kg", "lb"], ["°C", "°F"], ["L", "gal"]];
        let factor = [0.621371, 2.2046226, 0.0, 0.2641720];
        let (k, v) = (self.kind, self.value as f64);
        let o = if k == 2 { if self.back { (v - 32.0) * 5.0 / 9.0 } else { v * 9.0 / 5.0 + 32.0 } } else if self.back { v / factor[k] } else { v * factor[k] };
        let o = format!("{o:.2}").trim_end_matches('0').trim_end_matches('.').to_string();
        self.hits.clear();
        let mut u = Ui { g, r, s: ctx.s };
        let s = ctx.s;
        u.header("Unit converter", GREEN);
        let (x, w) = (u.left(), u.inner());
        let (a, b) = (self.back as usize, !self.back as usize);
        u.text(&format!("{} {}  =  {} {}", self.value, units[k][a], o, units[k][b]), x, r.1 + 27.0 * s, w, 32.0 * s, 20.0, true, 0, WHITE);
        let gap = 6.0 * s;
        let bw = (w - gap * 5.0) / 6.0;
        for (i, label) in ["−10", "−1", "+1", "+10", "Swap", "Unit"].iter().enumerate() {
            u.button(&mut self.hits, i as u32, x + i as f32 * (bw + gap), r.1 + 64.0 * s, bw, 22.0 * s, label, false);
        }
    }
    fn click(&mut self, x: f32, y: f32, _r: Rf, _size: TileSize) -> bool {
        let Some((i, _)) = self.hits.at(x, y) else { return false };
        match i {
            0 => self.value -= 10,
            1 => self.value -= 1,
            2 => self.value += 1,
            3 => self.value += 10,
            4 => self.back = !self.back,
            _ => (self.kind, self.back) = ((self.kind + 1) % 4, false),
        }
        true
    }
}
