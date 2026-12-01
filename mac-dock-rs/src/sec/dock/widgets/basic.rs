//! C# Widgets.cs (Clock, Calendar, System Monitor, Battery, Screenshot, Quick Actions) and WidgetCustomShot.cs.
use super::model::*;
use super::os::{self, Dt};
use super::paint::Tile;
use super::{shot, ShotReq};
use std::sync::{Arc, Mutex};

fn url_row(label: &str) -> Row {
    Row::buttons([(label, 1)])
}

// ===================================================================== Clock
#[derive(Default)]
pub struct Clock {
    zones: Option<Vec<(&'static str, Option<os::Zone>)>>,
}
const ZONES: [(&str, &str); 7] = [("UTC", "UTC"), ("New York", "Eastern Standard Time"), ("London", "GMT Standard Time"), ("Paris", "W. Europe Standard Time"), ("Mumbai", "India Standard Time"), ("Tokyo", "Tokyo Standard Time"), ("Sydney", "AUS Eastern Standard Time")];

impl Widget for Clock {
    fn meta(&self) -> &'static Meta {
        meta!("clock", "Clock", "System", false, "Analog clock tile. Click for the digital time and world clocks.")
    }
    fn sig(&mut self) -> String {
        let n = os::now();
        format!("{}{}{}", n.h, n.mi, n.s)
    }
    fn draw(&mut self, t: &mut Tile) {
        t.plate(rgb(0xFCFCFE), rgb(0xE2E2E8));
        let c = t.s / 2.0;
        let rad = t.s * 0.38;
        let at = |a: f32, r: f32| (c + a.sin() * r, c - a.cos() * r);
        for i in 0..12 {
            let a = i as f32 * std::f32::consts::PI / 6.0;
            let (p, q) = (at(a, rad * if i % 3 == 0 { 0.82 } else { 0.9 }), at(a, rad));
            t.g.line(p.0, p.1, q.0, q.1, 2.0, 0x5A28282E);
        }
        let n = os::now();
        let pi = std::f32::consts::PI;
        let sa = n.s as f32 * pi / 30.0;
        let ma = (n.mi as f32 + n.s as f32 / 60.0) * pi / 30.0;
        let ha = ((n.h % 12) as f32 + n.mi as f32 / 60.0) * pi / 6.0;
        for (a, len, wd, col) in [(ha, 0.5, 6.0, 0xFF28282E), (ma, 0.78, 4.0, 0xFF28282E), (sa, 0.86, 2.0, RED)] {
            let q = at(a, rad * len);
            t.g.line(c, c, q.0, q.1, wd, col);
        }
        t.g.fill_circle(c, c, 4.0, RED);
    }
    fn rows(&mut self, _cx: &mut Cx) -> Vec<Row> {
        let n = os::now();
        let utc = os::utc_now();
        let mut l = vec![Row::big(os::long_time(&n), os::date_text(&n, "dddd, d MMMM")), Row::title("World clocks")];
        let zones = self.zones.get_or_insert_with(|| ZONES.iter().map(|z| (z.0, os::zone(z.1))).collect());
        for (name, z) in zones.iter() {
            let Some(z) = z else { continue };
            let t = os::to_zone(Some(z), &utc);
            let d = t.day() - n.day();
            l.push(Row::line(*name, format!("{}{}", os::short_time(&t), if d > 0 { "  +1d" } else if d < 0 { "  -1d" } else { "" })));
        }
        l
    }
}

// ===================================================================== Calendar
pub struct Calendar;
impl Widget for Calendar {
    fn meta(&self) -> &'static Meta {
        meta!("calendar", "Calendar", "System", false, "Today's date as a tile. Click for the month.")
    }
    fn sig(&mut self) -> String {
        os::now().day().to_string()
    }
    fn draw(&mut self, t: &mut Tile) {
        t.plate(rgb(0xFEFEFF), rgb(0xECECF0));
        let s = t.s;
        t.band(s * 0.3, RED);
        let n = os::now();
        let day = os::date_text(&n, "ddd").to_uppercase();
        t.text(&day, s * 0.19, true, WHITE, 2.0, 2.0, s - 4.0, s * 0.3, 1);
        t.text(&n.d.to_string(), s * 0.5, false, rgb(0x1E1E22), 2.0, s * 0.3, s - 4.0, s * 0.68, 1);
    }
    fn rows(&mut self, _cx: &mut Cx) -> Vec<Row> {
        vec![Row::calendar()]
    }
}

// ===================================================================== System monitor
#[derive(Default)]
pub struct System {
    prev: (u64, u64, u64),
    net: Option<(std::time::Instant, u64, u64)>,
    cpu: f32,
    ram: f32,
    disk: f32,
    down: f64,
    up: f64,
    hist: Vec<f32>,
    disk_text: String,
}

fn gb(b: u64) -> String {
    format!("{:.0} GB", b as f64 / 1073741824.0)
}
fn rate(b: f64) -> String {
    if b > 1048576.0 {
        format!("{:.1} MB/s", b / 1048576.0)
    } else {
        format!("{:.0} KB/s", b / 1024.0)
    }
}
/// Bytes received and sent on the up hardware interfaces, and the Wi-Fi link speed.
pub fn net_counters() -> (u64, u64, u64) {
    use windows::Win32::NetworkManagement::IpHelper::*;
    let (mut rx, mut tx, mut wifi) = (0u64, 0u64, 0u64);
    unsafe {
        let mut t: *mut MIB_IF_TABLE2 = std::ptr::null_mut();
        if GetIfTable2(&mut t).0 == 0 && !t.is_null() {
            let rows = std::slice::from_raw_parts((*t).Table.as_ptr(), (*t).NumEntries as usize);
            for r in rows {
                // hardware interfaces only: filter drivers would count the same traffic again
                if r.OperStatus.0 != 1 || r.InterfaceAndOperStatusFlags._bitfield & 1 == 0 {
                    continue;
                }
                rx += r.InOctets;
                tx += r.OutOctets;
                if r.Type == 71 {
                    wifi = wifi.max(r.ReceiveLinkSpeed);
                }
            }
            FreeMibTable(t as *const _);
        }
    }
    (rx, tx, wifi)
}
/// (total, free) bytes of a drive or folder root.
pub fn disk_space(root: &str) -> Option<(u64, u64)> {
    use windows::Win32::Storage::FileSystem::GetDiskFreeSpaceExW;
    let w = crate::util::wide(root);
    let (mut total, mut free) = (0u64, 0u64);
    unsafe { GetDiskFreeSpaceExW(crate::util::pw(&w), None, Some(&mut total), Some(&mut free)).ok()? };
    Some((total, free))
}

impl Widget for System {
    fn meta(&self) -> &'static Meta {
        meta!("system", "System Monitor", "System", false, "Live CPU, memory and disk bars, with a CPU graph and network speed in the panel.")
    }
    fn tick(&mut self, _cx: &mut Cx) {
        use windows::Win32::Foundation::FILETIME;
        use windows::Win32::System::SystemInformation::{GlobalMemoryStatusEx, MEMORYSTATUSEX};
        let v = |f: FILETIME| ((f.dwHighDateTime as u64) << 32) | f.dwLowDateTime as u64;
        unsafe {
            let (mut i, mut k, mut u) = (FILETIME::default(), FILETIME::default(), FILETIME::default());
            if windows::Win32::System::Threading::GetSystemTimes(Some(&mut i), Some(&mut k), Some(&mut u)).is_ok() {
                let (i, k, u) = (v(i), v(k), v(u));
                let di = i.wrapping_sub(self.prev.0) as f64;
                let dt = (k.wrapping_sub(self.prev.1) + u.wrapping_sub(self.prev.2)) as f64;
                if self.prev.1 != 0 && dt > 0.0 {
                    self.cpu = (1.0 - di / dt).clamp(0.0, 1.0) as f32;
                }
                self.prev = (i, k, u);
            }
            let mut m = MEMORYSTATUSEX { dwLength: std::mem::size_of::<MEMORYSTATUSEX>() as u32, ..Default::default() };
            if GlobalMemoryStatusEx(&mut m).is_ok() {
                self.ram = m.dwMemoryLoad as f32 / 100.0;
            }
        }
        let root = std::env::var("SystemDrive").unwrap_or_else(|_| "C:".into()) + "\\";
        if let Some((total, free)) = disk_space(&root) {
            if total > 0 {
                self.disk = 1.0 - free as f32 / total as f32;
                self.disk_text = format!("{} of {}", gb(total - free), gb(total));
            }
        }
        let (rx, tx, _) = net_counters();
        if let Some((at, r0, t0)) = self.net {
            let secs = at.elapsed().as_secs_f64();
            if secs > 0.2 {
                self.down = rx.saturating_sub(r0) as f64 / secs;
                self.up = tx.saturating_sub(t0) as f64 / secs;
            }
        }
        self.net = Some((std::time::Instant::now(), rx, tx));
        self.hist.resize(60, 0.0);
        self.hist.remove(0);
        self.hist.push(self.cpu);
    }
    fn sig(&mut self) -> String {
        format!("{}|{}|{}", (self.cpu * 50.0) as i32, (self.ram * 50.0) as i32, (self.disk * 50.0) as i32)
    }
    fn draw(&mut self, t: &mut Tile) {
        t.plate(rgb(0x2C2C32), rgb(0x18181C));
        let s = t.s;
        let (bw, gap) = (s * 0.17, s * 0.1);
        let (x0, top, bh) = ((s - (3.0 * bw + 2.0 * gap)) / 2.0, s * 0.16, s * 0.52);
        for (i, (lab, v)) in [("CPU", self.cpu), ("RAM", self.ram), ("DISK", self.disk)].into_iter().enumerate() {
            let x = x0 + i as f32 * (bw + gap);
            t.g.fill_round(x, top, bw, bh, bw / 2.0, 0x2EFFFFFF);
            let fh = (bh * v).max(bw);
            t.g.fill_round(x, top + bh - fh, bw, fh, bw / 2.0, ramp(v));
            t.text(lab, s * 0.095, true, 0xBEFFFFFF, x - gap / 2.0, top + bh + 4.0, bw + gap, s * 0.13, 1);
        }
    }
    fn rows(&mut self, _cx: &mut Cx) -> Vec<Row> {
        let pct = |v: f32| format!("{}%", (v * 100.0) as i32);
        let mut h = self.hist.clone();
        h.resize(60, 0.0);
        vec![
            Row::title("System"),
            Row::bar("CPU", pct(self.cpu), self.cpu, ramp(self.cpu)),
            Row::graph(&h, BLUE),
            Row::bar("Memory", pct(self.ram), self.ram, ramp(self.ram)),
            Row::bar("Disk", self.disk_text.clone(), self.disk, ramp(self.disk)),
            Row::gap(),
            Row::line("Download", rate(self.down)),
            Row::line("Upload", rate(self.up)),
        ]
    }
}

// ===================================================================== Battery
pub struct Battery;
/// (has battery, 0..1, on mains, seconds left)
fn power() -> (bool, f32, bool, i64) {
    use windows::Win32::System::Power::{GetSystemPowerStatus, SYSTEM_POWER_STATUS};
    let mut p = SYSTEM_POWER_STATUS::default();
    if unsafe { GetSystemPowerStatus(&mut p) }.is_err() {
        return (false, 0.0, true, -1);
    }
    (p.BatteryFlag & 128 == 0, (p.BatteryLifePercent as f32 / 100.0).min(1.0), p.ACLineStatus == 1, if p.BatteryLifeTime == u32::MAX { -1 } else { p.BatteryLifeTime as i64 })
}
impl Widget for Battery {
    fn meta(&self) -> &'static Meta {
        meta!("battery", "Battery", "System", false, "Battery level ring with charging state. Shows AC on desktops.")
    }
    fn sig(&mut self) -> String {
        let p = power();
        format!("{}|{}|{}", p.0, (p.1 * 100.0) as i32, p.2)
    }
    fn draw(&mut self, t: &mut Tile) {
        let (has, pct, charging, _) = power();
        t.plate(rgb(0x2C2C32), rgb(0x18181C));
        let s = t.s;
        let (c, rad, wd) = (s * 0.5, s * 0.33, s * 0.09);
        t.g.stroke_circle(c, c, rad, wd, 0x32FFFFFF);
        let col = if !has { BLUE } else if charging { GREEN } else if pct < 0.2 { RED } else { WHITE };
        t.g.arc(c, c, rad, -90.0, if has { (360.0 * pct).min(359.99) } else { 359.99 }, wd, col);
        let txt = if has { format!("{}", (pct * 100.0) as i32) } else { "AC".into() };
        t.text(&txt, s * 0.25, true, WHITE, s * 0.17, s * 0.17, s * 0.66, s * 0.66, 1);
        if has && charging {
            // lightning bolt (C# draws the Segoe UI Symbol glyph)
            let (cx, top, h) = (c, s * 0.83 - s * 0.25, s * 0.17);
            let p = [(0.12, 0.0), (-0.28, 0.58), (-0.02, 0.58), (-0.12, 1.0), (0.28, 0.40), (0.02, 0.40)].map(|(x, y)| (cx + x * h, top + y * h));
            t.g.fill_poly(&p, GREEN);
        }
    }
    fn rows(&mut self, _cx: &mut Cx) -> Vec<Row> {
        let (has, pct, charging, secs) = power();
        if !has {
            return vec![Row::title("Battery"), Row::line("No battery", "Plugged in")];
        }
        let p = (pct * 100.0) as i32;
        let mut l = vec![Row::big(format!("{p}%"), if charging { "Charging" } else { "On battery" }), Row::bar("Charge", "", pct, if charging { GREEN } else { ramp(1.0 - pct) })];
        if !charging && secs > 0 {
            l.push(Row::line("Time left", format!("{} h {} min", secs / 3600, secs % 3600 / 60)));
        }
        l.push(url_row("Power & battery settings"));
        l
    }
    fn act(&mut self, _id: u32, cx: &mut Cx) {
        cx.run(|| crate::sys::shell_open("ms-settings:batterysaver"));
    }
}

// ===================================================================== Screenshot widgets
const SHOT_SCREEN: u32 = 1;
const SHOT_WINDOW: u32 = 2;
const SHOT_REGION: u32 = 3;
const SHOT_REPEAT: u32 = 4;
const SHOT_DELAY: u32 = 5; // 5, 6, 7 = 3, 5, 10 s
const SHOT_RECORD: u32 = 8;
const SHOT_FOLDER: u32 = 9;
const PRESET: u32 = 20; // 20.. = preset index
const REGION_DELAY: u32 = 60; // 60..62
const FIRE: u32 = 100; // 100 + code, after the panel left the screen
const DELAYS: [i32; 3] = [3, 5, 10];

fn fire_later(cx: &mut Cx, code: u32) {
    cx.close();
    cx.later(350, FIRE + code);
}

#[derive(Default)]
pub struct Screenshot;
impl Widget for Screenshot {
    fn meta(&self) -> &'static Meta {
        meta!("screenshot", "Screenshot", "Utilities", true, "One click takes a screenshot of this monitor: saved to your screenshot folder, copied, with a preview you can click or drag out. Right-click for region, window, timer and recording.")
    }
    fn sig(&mut self) -> String {
        let r = (shot().recording)();
        format!("{}|{}|{}", r, (shot().countdown)(), if r { os::tick_ms() / 500 % 2 } else { 0 })
    }
    fn animating(&self) -> bool {
        (shot().recording)()
    }
    fn draw(&mut self, t: &mut Tile) {
        t.plate(rgb(0x5E5CE6), rgb(0x323CAA));
        let s = t.s;
        let (m, len, w, wd) = (s * 0.24, s * 0.17, 0xF0FFFFFF, s * 0.05);
        let (l, tp, r, b) = (m, m, s - m, s - m);
        for p in [
            [(l, tp + len), (l, tp), (l + len, tp)],
            [(r - len, tp), (r, tp), (r, tp + len)],
            [(l, b - len), (l, b), (l + len, b)],
            [(r - len, b), (r, b), (r, b - len)],
        ] {
            t.g.polyline(&p, wd, w);
        }
        let rec = (shot().recording)();
        let dot = if rec { if os::tick_ms() / 500 % 2 == 0 { RED } else { 0x96FF453A } } else { w };
        t.g.fill_circle(s / 2.0, s / 2.0, s * 0.1, dot);
        let left = (shot().countdown)();
        if left > 0 {
            t.mid(&left.to_string(), s * 0.3, true, WHITE, 0.0, s);
        }
    }
    fn click(&mut self, cx: &mut Cx) -> bool {
        if (shot().countdown)() == 0 {
            fire_later(cx, SHOT_SCREEN);
        } else {
            cx.run(|| (shot().cancel)());
        }
        true
    }
    fn rows(&mut self, _cx: &mut Cx) -> Vec<Row> {
        let rec = (shot().recording)();
        vec![
            Row::title("Screenshot"),
            Row::buttons([("Screen", SHOT_SCREEN), ("Window", SHOT_WINDOW), ("Region", SHOT_REGION)]),
            Row::buttons([("Repeat last region", SHOT_REPEAT)]),
            Row::buttons([("3 s", SHOT_DELAY), ("5 s", SHOT_DELAY + 1), ("10 s", SHOT_DELAY + 2)]),
            Row::buttons([(if rec { "Stop recording" } else { "Record screen" }, SHOT_RECORD)]).color(RED).lit(&[rec]),
            Row::buttons([("Open Screenshots folder", SHOT_FOLDER)]),
        ]
    }
    fn act(&mut self, id: u32, cx: &mut Cx) {
        match id {
            SHOT_SCREEN..=SHOT_REPEAT | 5..=7 => fire_later(cx, id),
            SHOT_RECORD => {
                cx.close();
                cx.run(|| (shot().toggle_record)());
            }
            SHOT_FOLDER => cx.run(|| (shot().open_folder)()),
            _ if id >= FIRE => {
                let (req, delay) = match id - FIRE {
                    SHOT_WINDOW => (ShotReq::Window, 0),
                    SHOT_REGION => (ShotReq::Region(None), 0),
                    SHOT_REPEAT => (ShotReq::Repeat, 0),
                    c @ 5..=7 => (ShotReq::Monitor, DELAYS[(c - SHOT_DELAY) as usize]),
                    _ => (ShotReq::Monitor, 0),
                };
                cx.run(move || (shot().take)(req, delay));
            }
            _ => {}
        }
    }
}

#[derive(Default)]
pub struct CustomShot {
    /// Preset list as shown when the menu or panel was built (ids index into it).
    presets: Vec<String>,
}
impl CustomShot {
    fn reload(&mut self) {
        let mut l: Vec<String> = ["1280x720", "1920x1080", "16:9", "4:3", "1:1"].map(String::from).to_vec();
        // sizes saved by the area picker
        for s in os::opt("capture-presets").split(',') {
            if let Some((w, h)) = s.trim().split_once('x') {
                if let (Ok(w), Ok(h)) = (w.trim().parse::<u32>(), h.trim().parse::<u32>()) {
                    let p = format!("{w}x{h}");
                    if p != "1280x720" && p != "1920x1080" {
                        l.push(p);
                    }
                }
            }
        }
        l.truncate(30);
        self.presets = l;
    }
}
fn preset_label(p: &str) -> String {
    p.replace('x', " \u{00D7} ")
}
impl Widget for CustomShot {
    fn meta(&self) -> &'static Meta {
        meta!("customshot", "Custom Screenshot", "Utilities", true, "One click drags out the area to capture. Right-click for size presets, the last region, a window or a delay.")
    }
    fn sig(&mut self) -> String {
        (shot().countdown)().to_string()
    }
    fn draw(&mut self, t: &mut Tile) {
        t.plate(BLUE, rgb(0x0054BE));
        let s = t.s;
        let white = 0xF0FFFFFF;
        let (x, y, w, h, d) = (s * 0.22, s * 0.27, s * 0.46, s * 0.38, s * 0.04);
        // dashed rectangle: 2.2 on, 1.6 off, in pen widths
        let (on, step) = (d * 2.2, d * 3.8);
        let mut a = 0.0;
        while a < w {
            let n = on.min(w - a);
            t.g.fill_rect(x + a, y - d / 2.0, n, d, white);
            t.g.fill_rect(x + a, y + h - d / 2.0, n, d, white);
            a += step;
        }
        let mut a = 0.0;
        while a < h {
            let n = on.min(h - a);
            t.g.fill_rect(x - d / 2.0, y + a, d, n, white);
            t.g.fill_rect(x + w - d / 2.0, y + a, d, n, white);
            a += step;
        }
        let (px, py, arm) = (x + w, y + h, s * 0.14);
        t.g.line(px - arm, py, px + arm, py, s * 0.05, white);
        t.g.line(px, py - arm, px, py + arm, s * 0.05, white);
        let left = (shot().countdown)();
        if left > 0 {
            t.text(&left.to_string(), s * 0.34, true, WHITE, x, y, w, h, 1);
        }
    }
    fn click(&mut self, cx: &mut Cx) -> bool {
        if (shot().countdown)() > 0 {
            cx.run(|| (shot().cancel)());
        } else {
            fire_later(cx, SHOT_REGION);
        }
        true
    }
    fn menu(&mut self) -> Vec<Menu> {
        self.reload();
        let mut m: Vec<Menu> = self.presets.iter().enumerate().map(|(i, p)| Menu::item(format!("Capture {}", preset_label(p)), PRESET + i as u32)).collect();
        m.push(Menu::sep());
        m.push(Menu::item("Repeat Last Region", SHOT_REPEAT));
        m.push(Menu::item("Capture Window", SHOT_WINDOW));
        for (i, s) in DELAYS.iter().enumerate() {
            m.push(Menu::item(format!("Select Area After {s} s"), REGION_DELAY + i as u32));
        }
        m.push(Menu::item("Open Screenshots Folder", SHOT_FOLDER));
        m.push(Menu::sep());
        m
    }
    fn rows(&mut self, _cx: &mut Cx) -> Vec<Row> {
        self.reload();
        vec![
            Row::title("Custom Screenshot"),
            Row::buttons([("Select area", SHOT_REGION), ("Repeat", SHOT_REPEAT), ("Window", SHOT_WINDOW)]),
            Row::buttons(self.presets.iter().take(3).enumerate().map(|(i, p)| (preset_label(p), PRESET + i as u32))),
            Row::buttons([("3 s", REGION_DELAY), ("5 s", REGION_DELAY + 1), ("10 s", REGION_DELAY + 2)]),
            Row::buttons([("Open Screenshots folder", SHOT_FOLDER)]),
        ]
    }
    fn act(&mut self, id: u32, cx: &mut Cx) {
        match id {
            SHOT_REGION | SHOT_REPEAT | SHOT_WINDOW | PRESET..=59 | 60..=62 => fire_later(cx, id),
            SHOT_FOLDER => cx.run(|| (shot().open_folder)()),
            _ if id >= FIRE => {
                let (req, delay) = match id - FIRE {
                    SHOT_REPEAT => (ShotReq::Repeat, 0),
                    SHOT_WINDOW => (ShotReq::Window, 0),
                    c @ PRESET..=59 => (ShotReq::Region(self.presets.get((c - PRESET) as usize).cloned()), 0),
                    c @ 60..=62 => (ShotReq::Region(None), DELAYS[(c - REGION_DELAY) as usize]),
                    _ => (ShotReq::Region(None), 0),
                };
                cx.run(move || (shot().take)(req, delay));
            }
            _ => {}
        }
    }
}

// ===================================================================== Quick actions
#[derive(Default, Clone, Copy)]
struct Radio {
    wifi: Option<bool>,
    bt: Option<bool>,
    night: Option<bool>,
    saver: bool,
}
#[derive(Default)]
pub struct Quick {
    read: Arc<Mutex<(Option<Radio>, bool)>>, // (answer, busy)
    st: Radio,
    vol: f32,
    muted: bool,
    read_at: f64,
    hold: f64,
}
impl Quick {
    fn take(&mut self) {
        if let Ok(mut r) = self.read.lock() {
            if let Some(v) = r.0.take() {
                if os::unix() >= self.hold {
                    self.st = v;
                }
            }
        }
        if os::unix() >= self.hold {
            if let Some((v, m)) = crate::status::get_volume() {
                self.vol = v;
                self.muted = m;
            }
        }
    }
    fn flip(&mut self, i: u32, cx: &mut Cx) {
        let cur = match i {
            0 => self.st.wifi,
            1 => self.st.bt,
            _ => self.st.night,
        };
        let Some(cur) = cur else { return };
        let want = !cur;
        match i {
            0 => self.st.wifi = Some(want),
            1 => self.st.bt = Some(want),
            _ => self.st.night = Some(want),
        }
        self.hold = os::unix() + 4.0;
        self.read_at = 0.0;
        if i == 2 {
            cx.run(move || crate::sec::shell::nightlight::set_async(want));
        } else {
            os::spawn_mta(move || crate::netinfo::set_radio(i == 0, want));
        }
    }
}
impl Widget for Quick {
    fn meta(&self) -> &'static Meta {
        meta!("quick", "Quick Actions", "System", false, "Wi-Fi, Bluetooth, Night Light, Battery Saver and volume in one panel.")
    }
    fn tick(&mut self, _cx: &mut Cx) {
        self.take();
        let busy = self.read.lock().map(|r| r.1).unwrap_or(true);
        if busy || os::unix() - self.read_at < 3.0 || os::unix() < self.hold {
            return;
        }
        self.read_at = os::unix();
        let out = self.read.clone();
        if let Ok(mut r) = out.lock() {
            r.1 = true;
        }
        os::spawn_mta(move || {
            let r = Radio { wifi: crate::netinfo::radio_on_timeout(true, 4000), bt: crate::netinfo::radio_on_timeout(false, 4000), night: crate::sec::shell::nightlight::is_on(), saver: crate::sec::shell::batterysaver::is_on() };
            if let Ok(mut o) = out.lock() {
                *o = (Some(r), false);
            }
        });
    }
    fn sig(&mut self) -> String {
        self.take();
        format!("{:?}|{:?}|{:?}|{}|{}|{}", self.st.wifi, self.st.bt, self.st.night, self.st.saver, self.muted, (self.vol * 10.0) as i32)
    }
    fn draw(&mut self, t: &mut Tile) {
        t.plate(rgb(0x46464E), rgb(0x28282E));
        let s = t.s;
        let (d, gap) = (s * 0.3, s * 0.08);
        let x0 = (s - 2.0 * d - gap) / 2.0;
        let quiet = self.muted || self.vol <= 0.001;
        let on = [self.st.wifi == Some(true), self.st.bt == Some(true), self.st.night == Some(true), !self.muted];
        let col = [BLUE, BLUE, ORANGE, rgb(0xEBEBF0)];
        for i in 0..4 {
            let (x, y) = (x0 + (i % 2) as f32 * (d + gap), x0 + (i / 2) as f32 * (d + gap));
            let (cx, cy) = (x + d / 2.0, y + d / 2.0);
            t.g.fill_circle(cx, cy, d / 2.0, if on[i] { col[i] } else { 0x3CFFFFFF });
            let ink = if on[i] && i == 3 { rgb(0x323238) } else { WHITE };
            glyph(t, i, cx, cy, d * 0.5, ink, quiet);
        }
    }
    fn rows(&mut self, cx: &mut Cx) -> Vec<Row> {
        self.tick(cx);
        let mut vol = Row::bar("Volume", if self.muted { "Muted".to_string() } else { format!("{}%", (self.vol * 100.0) as i32) }, if self.muted { 0.0 } else { self.vol }, WHITE);
        vol.on_frac = 1;
        vec![
            Row::title("Quick Actions"),
            Row::buttons([("Wi-Fi", 1), ("Bluetooth", 2), ("Night Light", 3)]).lit(&[self.st.wifi == Some(true), self.st.bt == Some(true), self.st.night == Some(true)]),
            Row::buttons([("Battery Saver", 4)]).lit(&[self.st.saver]),
            vol,
            Row::buttons([(if self.muted { "Unmute" } else { "Mute" }, 5)]),
        ]
    }
    fn act(&mut self, id: u32, cx: &mut Cx) {
        match id {
            1..=3 => self.flip(id - 1, cx),
            4 => {
                let want = !self.st.saver;
                self.st.saver = want;
                self.hold = os::unix() + 3.0;
                cx.run(move || crate::sec::shell::batterysaver::set_async(want));
            }
            5 => {
                crate::status::toggle_mute();
                self.muted = !self.muted;
                self.hold = os::unix() + 2.0;
            }
            _ => {}
        }
    }
    fn frac(&mut self, _id: u32, f: f32) {
        if self.muted {
            crate::status::toggle_mute();
        }
        crate::status::set_volume(f);
        self.vol = f;
        self.muted = false;
        self.hold = os::unix() + 2.0;
    }
}

/// Vector stand-ins for the C# Segoe MDL2 glyphs (Wi-Fi, Bluetooth, moon, speaker) in a box of size `d`.
fn glyph(t: &mut Tile, i: usize, cx: f32, cy: f32, d: f32, c: u32, quiet: bool) {
    let w = d * 0.11;
    match i {
        0 => {
            let y = cy + d * 0.34;
            t.g.fill_circle(cx, y, d * 0.09, c);
            for k in 1..=3 {
                t.g.arc(cx, y, d * 0.24 * k as f32, 225.0, 90.0, w, c);
            }
        }
        1 => {
            let p = [(-0.26, -0.24), (0.24, 0.22), (0.0, 0.46), (0.0, -0.46), (0.24, -0.22), (-0.26, 0.24)].map(|(x, y)| (cx + x * d, cy + y * d));
            t.g.polyline(&p, w, c);
        }
        2 => {
            let mut p = vec![];
            super::paint::arc_pts(cx, cy, d * 0.44, d * 0.44, 20.0, 250.0, &mut p);
            let (a, b) = (*p.last().unwrap(), p[0]);
            super::paint::bezier([a, (cx - d * 0.2, cy - d * 0.05), (cx + d * 0.05, cy + d * 0.25), b], &mut p);
            t.g.fill_poly(&p, c);
        }
        _ => {
            let p = [(-0.42, -0.16), (-0.24, -0.16), (0.0, -0.4), (0.0, 0.4), (-0.24, 0.16), (-0.42, 0.16)].map(|(x, y)| (cx + x * d, cy + y * d));
            t.g.fill_poly(&p, c);
            if quiet {
                t.g.line(cx + d * 0.18, cy - d * 0.14, cx + d * 0.44, cy + d * 0.14, w, c);
                t.g.line(cx + d * 0.44, cy - d * 0.14, cx + d * 0.18, cy + d * 0.14, w, c);
            } else {
                for r in [0.22, 0.42] {
                    t.g.arc(cx, cy, d * r, -45.0, 90.0, w, c);
                }
            }
        }
    }
}

#[allow(dead_code)]
fn unused(_: Dt) {}
