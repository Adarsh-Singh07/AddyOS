//! C# WidgetsMore2.cs: Now Playing, Clipboard History, Calculator, Folder Stack, Next Meeting, Top Apps, Wi-Fi.
//! Clipboard, calculator and calendar data come from other sections through the providers in widgets.rs.
use super::model::*;
use super::os;
use super::paint::Tile;
use crate::gfx::{Img, Pixels};
use std::collections::HashMap;
use std::rc::Rc;
use std::sync::{Arc, Mutex};

// ===================================================================== Now Playing
#[derive(Default)]
pub struct NowPlaying {
    art: Option<(usize, Rc<Img>)>,
}
struct Playing {
    title: String,
    artist: String,
    playing: bool,
}
impl NowPlaying {
    fn media(&mut self) -> Option<Playing> {
        if let Some(i) = crate::sec::media::feed::info() {
            match &i.art {
                Some(a) => {
                    let k = Arc::as_ptr(a) as usize;
                    if self.art.as_ref().map(|c| c.0) != Some(k) {
                        self.art = Img::from_pixels(Pixels { w: a.w, h: a.h, bgra: a.bgra.clone() }).map(|img| (k, Rc::new(img)));
                    }
                }
                None => self.art = None,
            }
            return Some(Playing { title: i.title.clone(), artist: i.artist.clone(), playing: i.playing });
        }
        // the shared feed is off: the dock's own now-playing poller (no cover art)
        self.art = None;
        let n = crate::app().media.get();
        n.active.then(|| Playing { title: n.title, artist: n.artist, playing: n.playing })
    }
}
impl Widget for NowPlaying {
    fn meta(&self) -> &'static Meta {
        meta!("nowplaying", "Now Playing", "Media and fun", false, "What is playing, with album art and play, pause and skip buttons.")
    }
    fn sig(&mut self) -> String {
        match self.media() {
            Some(m) => format!("{}|{}|{}", m.title, m.playing, self.art.as_ref().map(|a| a.0).unwrap_or(0)),
            None => String::new(),
        }
    }
    fn draw(&mut self, t: &mut Tile) {
        let m = self.media();
        t.plate(rgb(0xFC506E), rgb(0xBE1E50));
        if let Some((_, a)) = &self.art {
            return t.cover(a);
        }
        let s = t.s;
        if m.map(|m| m.playing).unwrap_or(false) {
            t.g.fill_rect(s * 0.34, s * 0.3, s * 0.11, s * 0.4, WHITE);
            t.g.fill_rect(s * 0.55, s * 0.3, s * 0.11, s * 0.4, WHITE);
        } else {
            t.g.fill_poly(&[(s * 0.37, s * 0.28), (s * 0.74, s * 0.5), (s * 0.37, s * 0.72)], WHITE);
        }
    }
    fn rows(&mut self, _cx: &mut Cx) -> Vec<Row> {
        let mut l = vec![Row::title("Now Playing")];
        let Some(m) = self.media() else {
            l.push(Row::line("Nothing is playing", ""));
            return l;
        };
        l.push(Row::entry(self.art.as_ref().map(|a| a.1.clone()), os::clean(&m.title), "", 0));
        if !m.artist.is_empty() {
            l.push(Row::line(os::clean(&m.artist), ""));
        }
        l.push(Row::buttons([("Previous", 1), (if m.playing { "Pause" } else { "Play" }, 2), ("Next", 3)]));
        l
    }
    fn act(&mut self, id: u32, _cx: &mut Cx) {
        if crate::sec::media::feed::info().is_some() {
            match id {
                1 => crate::sec::media::feed::previous(),
                2 => crate::sec::media::feed::toggle_play_pause(),
                _ => crate::sec::media::feed::next(),
            }
        } else {
            match id {
                1 => crate::media::prev(),
                2 => crate::media::play_pause(),
                _ => crate::media::next(),
            }
        }
    }
}

// ===================================================================== Clipboard history
#[derive(Default)]
pub struct ClipHistory {
    shown: Vec<String>,
}
impl Widget for ClipHistory {
    fn meta(&self) -> &'static Meta {
        meta!("clipboard", "Clipboard History", "Utilities", false, "Recent copies from the Island clipboard. Click one to copy it again.")
    }
    fn draw(&mut self, t: &mut Tile) {
        t.plate(rgb(0xBE8C5A), rgb(0x8C5E36));
        let s = t.s;
        t.g.fill_round(s * 0.22, s * 0.2, s * 0.56, s * 0.64, s * 0.06, WHITE);
        t.g.fill_round(s * 0.37, s * 0.13, s * 0.26, s * 0.13, s * 0.04, rgb(0x5A5A60));
        for i in 0..3 {
            let y = s * (0.4 + 0.13 * i as f32);
            t.g.fill_rect(s * 0.31, y - s * 0.02, s * 0.38, s * 0.04, rgb(0xAAAAB2));
        }
    }
    fn rows(&mut self, _cx: &mut Cx) -> Vec<Row> {
        let mut l = vec![Row::title("Clipboard History")];
        if !os::opt_bool("island-clipboard", true) {
            l.push(Row::line("History is off", ""));
            l.push(Row::buttons([("Turn on history", 1)]));
            return l;
        }
        self.shown = super::clips();
        self.shown.truncate(8);
        if self.shown.is_empty() {
            l.push(Row::line("Nothing copied yet", ""));
        }
        for (i, t) in self.shown.iter().enumerate() {
            let one = t.split_whitespace().collect::<Vec<_>>().join(" ");
            let label = if one.chars().count() > 34 { format!("{}...", one.chars().take(34).collect::<String>()) } else { one };
            l.push(Row::entry(None, os::clean(&label), "", 10 + i as u32));
        }
        l
    }
    fn act(&mut self, id: u32, _cx: &mut Cx) {
        if id == 1 {
            os::set_opt("island-clipboard", "on");
        } else if let Some(t) = self.shown.get(id.wrapping_sub(10) as usize) {
            os::copy(t);
        }
    }
}

// ===================================================================== Calculator and converter
#[derive(Default)]
pub struct Calculator {
    input: String,
}
impl Widget for Calculator {
    fn meta(&self) -> &'static Meta {
        meta!("calculator", "Calculator and Converter", "Utilities", false, "Sums, percentages, units and currencies, using the Island calculator.")
    }
    fn draw(&mut self, t: &mut Tile) {
        t.plate(rgb(0x46464E), rgb(0x222228));
        let s = t.s;
        let (d, gap) = (s * 0.32, s * 0.06);
        let x0 = (s - 2.0 * d - gap) / 2.0;
        for (i, k) in ["+", "-", "x", "="].into_iter().enumerate() {
            let (x, y) = (x0 + (i % 2) as f32 * (d + gap), x0 + (i / 2) as f32 * (d + gap));
            t.g.fill_circle(x + d / 2.0, y + d / 2.0, d / 2.0, if i == 3 { ORANGE } else { 0x3CFFFFFF });
            t.text(k, d * 0.56, true, WHITE, x, y, d, d, 1);
        }
    }
    fn rows(&mut self, _cx: &mut Cx) -> Vec<Row> {
        let mut l = vec![Row::title("Calculator")];
        if self.input.is_empty() {
            l.push(Row::line("e.g. 18% of 2400, 5 km in miles", ""));
        } else {
            l.push(Row::line(os::clean(&self.input), ""));
            l.push(Row::title(super::calculate(&self.input).map(|r| os::clean(&r)).unwrap_or_else(|| "No answer".into())));
        }
        l.push(Row::buttons([("Enter", 1), ("Copy", 2)]));
        l
    }
    fn act(&mut self, id: u32, cx: &mut Cx) {
        if id == 1 {
            cx.0.push(Fx::Prompt { title: "Calculate".into(), initial: self.input.clone(), id: 1, reopen: true });
        } else if let Some(r) = super::calculate(&self.input) {
            os::copy(&r);
        }
    }
    fn prompted(&mut self, _id: u32, text: String, _cx: &mut Cx) {
        self.input = text.trim().to_string();
    }
}

// ===================================================================== Folder stack
#[derive(Clone)]
struct Recent {
    path: String,
    name: String,
    key: String,
}
#[derive(Default)]
struct StackData {
    files: Vec<Recent>,
    thumbs: Vec<(String, Pixels)>,
    desktop: bool,
    busy: bool,
    fresh: bool,
}
#[derive(Default)]
pub struct FolderStack {
    data: Arc<Mutex<StackData>>,
    imgs: HashMap<String, Rc<Img>>,
    files: Vec<Recent>,
    desktop: bool,
    read_at: f64,
}
impl FolderStack {
    fn folder(&self) -> String {
        use windows::Win32::UI::Shell::{FOLDERID_Desktop, FOLDERID_Downloads};
        os::known_folder(if self.desktop { &FOLDERID_Desktop } else { &FOLDERID_Downloads })
    }
    fn take(&mut self) {
        let Ok(mut d) = self.data.lock() else { return };
        for (k, p) in d.thumbs.drain(..) {
            if let Some(i) = Img::from_pixels(p) {
                self.imgs.insert(k, Rc::new(i));
            }
        }
        if d.fresh && d.desktop == self.desktop {
            d.fresh = false;
            self.files = d.files.clone();
            let keys: Vec<&String> = self.files.iter().map(|f| &f.key).collect();
            self.imgs.retain(|k, _| keys.contains(&k));
        }
    }
    fn read(&mut self) {
        let busy = self.data.lock().map(|d| d.busy).unwrap_or(true);
        if busy {
            return;
        }
        self.read_at = os::unix();
        let (which, dir, out) = (self.desktop, self.folder(), self.data.clone());
        let known: Vec<String> = self.imgs.keys().cloned().collect();
        if let Ok(mut d) = out.lock() {
            d.busy = true;
        }
        os::spawn_sta(move || {
            use std::os::windows::fs::MetadataExt;
            let mut list: Vec<(std::time::SystemTime, Recent)> = std::fs::read_dir(&dir)
                .map(|r| {
                    r.flatten()
                        .filter_map(|e| {
                            let m = e.metadata().ok()?;
                            if m.file_attributes() & 6 != 0 {
                                return None; // hidden or system
                            }
                            let t = m.modified().ok()?;
                            let path = e.path().to_string_lossy().into_owned();
                            let key = format!("{path}|{}", m.last_write_time());
                            Some((t, Recent { path, name: e.file_name().to_string_lossy().into_owned(), key }))
                        })
                        .collect()
                })
                .unwrap_or_default();
            list.sort_by(|a, b| b.0.cmp(&a.0));
            let files: Vec<Recent> = list.into_iter().take(7).map(|x| x.1).collect();
            let thumbs: Vec<(String, Pixels)> = files.iter().filter(|f| !known.contains(&f.key)).filter_map(|f| os::thumbnail(&f.path, 64).map(|p| (f.key.clone(), p))).collect();
            if let Ok(mut d) = out.lock() {
                *d = StackData { files, thumbs, desktop: which, busy: false, fresh: true };
            }
        });
    }
    fn show(&mut self, desktop: bool) {
        if self.desktop == desktop {
            return;
        }
        self.desktop = desktop;
        self.files.clear();
        self.read_at = 0.0;
        self.read();
    }
}
impl Widget for FolderStack {
    fn meta(&self) -> &'static Meta {
        meta!("folderstack", "Folder Stack", "Utilities", false, "The newest files in Downloads or Desktop. Click one to open it.")
    }
    fn tick(&mut self, _cx: &mut Cx) {
        self.take();
        if os::unix() - self.read_at >= 15.0 {
            self.read();
        }
    }
    fn draw(&mut self, t: &mut Tile) {
        t.plate(rgb(0x6EC4FA), rgb(0x328CDC));
        let s = t.s;
        t.g.fill_round(s * 0.18, s * 0.24, s * 0.3, s * 0.18, s * 0.05, WHITE);
        t.g.fill_round(s * 0.18, s * 0.33, s * 0.64, s * 0.43, s * 0.07, WHITE);
    }
    fn live(&self) -> bool {
        false
    }
    fn rows(&mut self, cx: &mut Cx) -> Vec<Row> {
        self.tick(cx);
        let mut l = vec![Row::buttons([("Downloads", 1), ("Desktop", 2)]).lit(&[!self.desktop, self.desktop])];
        if self.files.is_empty() {
            let reading = self.data.lock().map(|d| d.busy).unwrap_or(false);
            l.push(Row::line(if reading { "Loading..." } else { "No files" }, ""));
        }
        for (i, f) in self.files.iter().enumerate() {
            l.push(Row::entry(self.imgs.get(&f.key).cloned(), os::clean(&os::cut(&f.name, 36)), "", 10 + i as u32));
        }
        l.push(Row::buttons([("Open folder", 3)]));
        l
    }
    fn act(&mut self, id: u32, cx: &mut Cx) {
        match id {
            1 => self.show(false),
            2 => self.show(true),
            3 => cx.open(self.folder()),
            _ => {
                if let Some(f) = self.files.get(id.wrapping_sub(10) as usize) {
                    cx.open(f.path.clone());
                }
            }
        }
    }
}

// ===================================================================== Next meeting
#[derive(Default)]
pub struct NextMeeting;
impl Widget for NextMeeting {
    fn meta(&self) -> &'static Meta {
        meta!("meeting", "Next Meeting", "Productivity", false, "Your next calendar event (Island calendar sources or an open Outlook), with a Join button.")
    }
    fn sig(&mut self) -> String {
        match super::meeting().0 {
            Some(e) => format!("{}|{}|{}|{}", e.title, e.start.secs(), e.start.secs() <= os::now().secs(), os::now().d),
            None => String::new(),
        }
    }
    fn draw(&mut self, t: &mut Tile) {
        t.plate(rgb(0xFEFEFF), rgb(0xE8E8EE));
        let e = super::meeting().0;
        let now = os::now();
        let top = match &e {
            None => "NEXT".to_string(),
            Some(e) if e.start.secs() <= now.secs() => "NOW".into(),
            Some(e) if e.start.day() == now.day() => "TODAY".into(),
            Some(e) => os::date_text(&e.start, "ddd").to_uppercase(),
        };
        let s = t.s;
        t.mid(&top, s * 0.16, true, RED, s * 0.14, s * 0.26);
        let time = e.map(|e| format!("{:02}:{:02}", e.start.h, e.start.mi)).unwrap_or_else(|| "--".into());
        t.mid(&time, s * 0.3, true, rgb(0x1E1E22), s * 0.42, s * 0.42);
    }
    fn rows(&mut self, _cx: &mut Cx) -> Vec<Row> {
        let (e, has_source) = super::meeting();
        let mut l = vec![Row::title("Next Meeting")];
        let Some(e) = e else {
            l.push(Row::line(if has_source { "Nothing in the next 48 hours" } else { "No calendar found yet" }, ""));
            l.push(Row::buttons([("Calendar settings", 1)]));
            return l;
        };
        l.push(Row::line(os::cut(&os::clean(&e.title), 36), ""));
        l.push(Row::big(os::short_time(&e.start), format!("{} until {}", os::date_text(&e.start, "dddd, d MMMM"), os::short_time(&e.end))));
        if e.join_url.to_ascii_lowercase().starts_with("https://") {
            l.push(Row::buttons([("Join", 2)]));
        }
        l
    }
    fn act(&mut self, id: u32, cx: &mut Cx) {
        if id == 1 {
            cx.close();
            cx.run(|| crate::app().set.show(3));
        } else if let Some(e) = super::meeting().0 {
            if e.join_url.to_ascii_lowercase().starts_with("https://") {
                cx.open(e.join_url);
            }
        }
    }
}

// ===================================================================== Top apps by memory
#[derive(Clone)]
struct AppUse {
    name: String,
    bytes: u64,
    window: bool,
}
#[derive(Default)]
pub struct TopApps {
    shared: Arc<Mutex<(Vec<AppUse>, bool)>>,
    shown: Vec<AppUse>,
    read_at: f64,
}
fn protected(n: &str) -> bool {
    n.to_ascii_lowercase().starts_with("macdock") || ["explorer", "dwm", "ApplicationFrameHost", "TextInputHost", "SystemSettings"].iter().any(|p| p.eq_ignore_ascii_case(n))
}
/// (pid, exe name without ".exe") of every process.
fn processes() -> Vec<(u32, String)> {
    use windows::Win32::System::Diagnostics::ToolHelp::*;
    let mut out = vec![];
    unsafe {
        let Ok(snap) = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0) else { return out };
        let mut e = PROCESSENTRY32W { dwSize: std::mem::size_of::<PROCESSENTRY32W>() as u32, ..Default::default() };
        let mut ok = Process32FirstW(snap, &mut e).is_ok();
        while ok {
            let n = crate::util::from_wide(&e.szExeFile);
            let stem = if n.len() > 4 && n.is_char_boundary(n.len() - 4) && n[n.len() - 4..].eq_ignore_ascii_case(".exe") { n[..n.len() - 4].to_string() } else { n };
            out.push((e.th32ProcessID, stem));
            ok = Process32NextW(snap, &mut e).is_ok();
        }
        let _ = windows::Win32::Foundation::CloseHandle(snap);
    }
    out
}
fn working_set(pid: u32) -> u64 {
    use windows::Win32::System::ProcessStatus::{GetProcessMemoryInfo, PROCESS_MEMORY_COUNTERS};
    use windows::Win32::System::Threading::{OpenProcess, PROCESS_QUERY_LIMITED_INFORMATION};
    unsafe {
        let Ok(h) = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid) else { return 0 };
        let mut c = PROCESS_MEMORY_COUNTERS::default();
        let ok = GetProcessMemoryInfo(h, &mut c, std::mem::size_of::<PROCESS_MEMORY_COUNTERS>() as u32).is_ok();
        let _ = windows::Win32::Foundation::CloseHandle(h);
        if ok {
            c.WorkingSetSize as u64
        } else {
            0
        }
    }
}
/// Visible, unowned top-level windows with their process ids (.NET MainWindowHandle).
fn main_windows() -> Vec<(isize, u32)> {
    use windows::core::BOOL;
    use windows::Win32::Foundation::{HWND, LPARAM};
    use windows::Win32::UI::WindowsAndMessaging::*;
    unsafe extern "system" fn each(h: HWND, lp: LPARAM) -> BOOL {
        let v = &mut *(lp.0 as *mut Vec<(isize, u32)>);
        if IsWindowVisible(h).as_bool() && GetWindow(h, GW_OWNER).map(|o| o.0.is_null()).unwrap_or(true) {
            let mut pid = 0;
            GetWindowThreadProcessId(h, Some(&mut pid));
            v.push((h.0 as isize, pid));
        }
        true.into()
    }
    let mut v: Vec<(isize, u32)> = vec![];
    unsafe {
        let _ = EnumWindows(Some(each), LPARAM(&mut v as *mut _ as isize));
    }
    v
}
fn app_size(b: u64) -> String {
    if b >= 1073741824 {
        format!("{:.1} GB", b as f64 / 1073741824.0)
    } else {
        format!("{} MB", b / 1048576)
    }
}
impl TopApps {
    fn list(&self) -> Vec<AppUse> {
        self.shared.lock().map(|s| s.0.clone()).unwrap_or_default()
    }
}
impl Widget for TopApps {
    fn meta(&self) -> &'static Meta {
        meta!("topapps", "Top Apps", "System", false, "The six apps using the most memory. Close asks an app to close its window; nothing is force-quit.")
    }
    fn tick(&mut self, _cx: &mut Cx) {
        let busy = self.shared.lock().map(|s| s.1).unwrap_or(true);
        if busy || os::unix() - self.read_at < 5.0 {
            return;
        }
        self.read_at = os::unix();
        let out = self.shared.clone();
        if let Ok(mut s) = out.lock() {
            s.1 = true;
        }
        std::thread::spawn(move || {
            let me = std::process::id();
            let all = processes();
            let mut by: HashMap<String, AppUse> = HashMap::new();
            for (pid, name) in all.iter().filter(|p| p.0 != 0 && p.0 != me) {
                by.entry(name.to_lowercase()).or_insert_with(|| AppUse { name: name.clone(), bytes: 0, window: false }).bytes += working_set(*pid);
            }
            let mut top: Vec<AppUse> = by.into_values().collect();
            top.sort_by(|a, b| b.bytes.cmp(&a.bytes));
            top.truncate(6);
            let wins = main_windows();
            for u in &mut top {
                u.window = !protected(&u.name) && all.iter().any(|(pid, n)| *pid != me && n.eq_ignore_ascii_case(&u.name) && wins.iter().any(|w| w.1 == *pid));
            }
            if let Ok(mut s) = out.lock() {
                *s = (top, false);
            }
        });
    }
    fn sig(&mut self) -> String {
        self.list().first().map(|a| format!("{}|{}", a.name, app_size(a.bytes))).unwrap_or_default()
    }
    fn draw(&mut self, t: &mut Tile) {
        t.plate(rgb(0x2C2C32), rgb(0x18181C));
        let a = self.list();
        let s = t.s;
        for i in 0..3 {
            let frac = match (a.get(i), a.first()) {
                (Some(x), Some(f)) if f.bytes > 0 => x.bytes as f32 / f.bytes as f32,
                _ => 0.2,
            };
            let (w, h) = (s * 0.66 * frac.max(0.15), s * 0.12);
            t.g.fill_round(s * 0.17, s * (0.24 + 0.2 * i as f32), w, h, h / 2.0, if i == 0 { ORANGE } else { BLUE });
        }
    }
    fn rows(&mut self, cx: &mut Cx) -> Vec<Row> {
        self.tick(cx);
        self.shown = self.list();
        let mut l = vec![Row::title("Top apps by memory")];
        if self.shown.is_empty() {
            l.push(Row::line("Measuring...", ""));
        }
        for (i, u) in self.shown.iter().enumerate() {
            let name = if u.name.chars().count() > 22 { format!("{}...", u.name.chars().take(20).collect::<String>()) } else { u.name.clone() };
            let mut row = Row::entry(None, os::clean(&name), app_size(u.bytes), 0);
            if u.window {
                row = row.side("Close", 10 + i as u32);
            }
            l.push(row);
        }
        l
    }
    /// A polite close, the same as the window's X button. Never a kill, never MacDock.
    fn act(&mut self, id: u32, _cx: &mut Cx) {
        let Some(u) = self.shown.get(id.wrapping_sub(10) as usize) else { return };
        if protected(&u.name) {
            return;
        }
        let name = u.name.clone();
        self.read_at = 0.0;
        std::thread::spawn(move || {
            use windows::Win32::Foundation::{HWND, LPARAM, WPARAM};
            use windows::Win32::UI::WindowsAndMessaging::{PostMessageW, WM_CLOSE};
            let me = std::process::id();
            let wins = main_windows();
            for (pid, n) in processes() {
                if pid == me || !n.eq_ignore_ascii_case(&name) {
                    continue;
                }
                if let Some(w) = wins.iter().find(|w| w.1 == pid) {
                    unsafe {
                        let _ = PostMessageW(Some(HWND(w.0 as *mut _)), WM_CLOSE, WPARAM(0), LPARAM(0));
                    }
                }
            }
        });
    }
}

// ===================================================================== Wi-Fi
#[derive(Clone, Default)]
struct Link {
    name: Option<String>,
    signal: u32,
    speed: u64,
    blocked: bool,
}
#[derive(Default)]
pub struct Wifi {
    shared: Arc<Mutex<(Option<Link>, bool)>>,
    read_at: f64,
}
impl Wifi {
    fn link(&self) -> Option<Link> {
        self.shared.lock().ok().and_then(|s| s.0.clone())
    }
}
/// Location access switched off hides the network list on current Windows builds.
fn location_blocked() -> bool {
    use windows::Win32::System::Registry::*;
    let key = crate::util::wide("Software\\Microsoft\\Windows\\CurrentVersion\\CapabilityAccessManager\\ConsentStore\\location");
    let name = crate::util::wide("Value");
    let mut buf = [0u16; 16];
    let mut n = 32u32;
    let r = unsafe { RegGetValueW(HKEY_CURRENT_USER, crate::util::pw(&key), crate::util::pw(&name), RRF_RT_REG_SZ, None, Some(buf.as_mut_ptr() as *mut _), Some(&mut n)) };
    r.is_ok() && crate::util::from_wide(&buf) == "Deny"
}
impl Widget for Wifi {
    fn meta(&self) -> &'static Meta {
        meta!("wifi", "Wi-Fi", "System", false, "Network name, signal strength and link speed.")
    }
    fn tick(&mut self, _cx: &mut Cx) {
        let busy = self.shared.lock().map(|s| s.1).unwrap_or(true);
        if busy || os::unix() - self.read_at < 20.0 {
            return;
        }
        self.read_at = os::unix();
        let out = self.shared.clone();
        if let Ok(mut s) = out.lock() {
            s.1 = true;
        }
        os::spawn_mta(move || {
            let mut k = Link { blocked: location_blocked(), ..Default::default() };
            if let Some(n) = crate::netinfo::wifi_scan_timeout(5000).and_then(|v| v.into_iter().find(|n| n.connected)) {
                k.name = Some(n.name);
                k.signal = n.signal.min(100);
                k.speed = super::basic::net_counters().2;
            }
            if let Ok(mut s) = out.lock() {
                *s = (Some(k), false);
            }
        });
    }
    fn sig(&mut self) -> String {
        match self.link() {
            Some(Link { name: Some(n), signal, .. }) => format!("{n}|{}", signal / 10),
            _ => String::new(),
        }
    }
    fn draw(&mut self, t: &mut Tile) {
        t.plate(rgb(0x3496FF), rgb(0x0A64DC));
        let bars = match self.link() {
            Some(Link { name: Some(_), signal, .. }) => {
                if signal > 66 {
                    3
                } else if signal > 33 {
                    2
                } else {
                    1
                }
            }
            _ => 0,
        };
        let s = t.s;
        let (cx, cy, off) = (s / 2.0, s * 0.7, 0x5AFFFFFF);
        t.g.fill_circle(cx, cy, s * 0.055, if bars > 0 { WHITE } else { off });
        for i in 1..=3 {
            t.g.arc(cx, cy, s * 0.15 * i as f32, 225.0, 90.0, s * 0.07, if bars >= i { WHITE } else { off });
        }
    }
    fn rows(&mut self, cx: &mut Cx) -> Vec<Row> {
        self.tick(cx);
        let mut l = vec![Row::title("Wi-Fi")];
        match self.link() {
            None => l.push(Row::line("Checking...", "")),
            Some(Link { name: None, blocked, .. }) => l.push(Row::line(if blocked { "Turn on location access to see Wi-Fi" } else { "Not connected" }, "")),
            Some(Link { name: Some(n), signal, speed, .. }) => {
                l.push(Row::line("Network", os::clean(&n)));
                l.push(Row::bar("Signal", format!("{signal}%"), signal as f32 / 100.0, if signal > 40 { GREEN } else { ORANGE }));
                if speed > 0 {
                    l.push(Row::line("Link speed", format!("{} Mbps", speed / 1_000_000)));
                }
            }
        }
        l.push(Row::buttons([("Wi-Fi settings", 1)]));
        l
    }
    fn act(&mut self, _id: u32, cx: &mut Cx) {
        cx.open("ms-settings:network-wifi");
    }
}
