//! AI apps (C# AiApps / IslandAiApps), Shortcuts (IslandLauncher) and Controls (IslandControls) cards.
use super::*;
use crate::gfx::{Img, Pixels};
use crate::util::expand_env;
use std::collections::HashMap;
use std::rc::Rc;
use std::sync::Mutex;
use std::time::{Duration, Instant};
use windows::Win32::System::Com::*;
use windows::Win32::UI::Shell::*;

pub fn make(id: &str) -> Option<Box<dyn Card>> {
    Some(match id {
        "aiapps" => Box::new(Ai { hits: Hits::default() }),
        "launcher" => Box::new(Launcher { hits: Hits::default(), pins: vec![], recent: vec![], read: None }),
        "controls" => Box::new(Controls { hits: Hits::default() }),
        _ => return None,
    })
}

// ---------- icons (loaded once each on a worker) ----------

static PIXELS: Mutex<Option<HashMap<String, Option<(i32, i32, Vec<u8>)>>>> = Mutex::new(None);
thread_local!(static IMGS: std::cell::RefCell<HashMap<String, Rc<Img>>> = Default::default());

fn cached(path: &str) -> Option<Rc<Img>> {
    if path.is_empty() {
        return None;
    }
    if let Some(i) = IMGS.with(|m| m.borrow().get(path).cloned()) {
        return Some(i);
    }
    let mut lock = PIXELS.lock().unwrap();
    let map = lock.get_or_insert_with(HashMap::new);
    match map.get(path) {
        Some(Some((w, h, px))) => {
            let img = Rc::new(Img::from_pixels(Pixels { w: *w, h: *h, bgra: px.clone() })?);
            IMGS.with(|m| m.borrow_mut().insert(path.into(), img.clone()));
            Some(img)
        }
        Some(None) => None, // loading, or no icon
        None => {
            map.insert(path.into(), None);
            let p = path.to_string();
            std::thread::spawn(move || {
                unsafe {
                    let _ = CoInitializeEx(None, COINIT_APARTMENTTHREADED);
                }
                if let Some(px) = shell_image(&p).or_else(|| crate::icons::extract_exe_icon(&p)) {
                    if let Some(m) = PIXELS.lock().unwrap().as_mut() {
                        m.insert(p, Some((px.w, px.h, px.bgra)));
                    }
                }
                unsafe { CoUninitialize() }
            });
            None
        }
    }
}

fn shell_image(path: &str) -> Option<Pixels> {
    unsafe {
        let w = crate::util::wide(path);
        let f: IShellItemImageFactory = SHCreateItemFromParsingName(crate::util::pw(&w), None).ok()?;
        let bmp = f.GetImage(windows::Win32::Foundation::SIZE { cx: 64, cy: 64 }, SIIGBF_BIGGERSIZEOK | SIIGBF_ICONONLY).ok()?;
        let px = Pixels::from_hbitmap(bmp);
        let _ = windows::Win32::Graphics::Gdi::DeleteObject(bmp.into());
        px
    }
}

/// The file's icon, or its initial in a rounded tile while there is none.
pub fn icon(u: &mut Ui, path: &str, name: &str, x: f32, y: f32, d: f32, tint: u32) {
    if let Some(i) = cached(path) {
        u.g.image(&i, x, y, d, d, 1.0);
        return;
    }
    u.g.fill_round(x, y, d, d, d * 0.28, with_alpha(tint, 0.5));
    let letter = name.chars().next().map(|c| c.to_uppercase().collect::<String>()).unwrap_or_else(|| "?".into());
    u.g.text(&letter, x, y, d, d, d * 0.55, true, 1, true, false, WHITE);
}

// ---------- AI assistants ----------

#[derive(Clone)]
struct AiEntry {
    id: String,
    name: String,
    home: String,
    app: Option<&'static str>,
    prefix: Option<&'static str>,
    back: u32,
}

pub const AI_OPTS: &[(&str, &str)] = &[("claude", "Claude"), ("chatgpt", "ChatGPT"), ("gemini", "Gemini"), ("copilot", "Copilot"), ("perplexity", "Perplexity"), ("grok", "Grok"), ("deepseek", "DeepSeek"), ("metaai", "Meta AI"), ("mistral", "Le Chat"), ("notebooklm", "NotebookLM")];

/// (id, name, tile colour, home, desktop app name, AppUserModelID prefix)
const BUILT_IN: &[(&str, &str, u32, &str, Option<&str>, Option<&str>)] = &[
    ("claude", "Claude", 0xFFD97757, "https://claude.ai/new", Some("Claude"), Some("Claude_")),
    ("chatgpt", "ChatGPT", 0xFF108C6E, "https://chatgpt.com/", Some("ChatGPT"), Some("OpenAI.ChatGPT-Desktop_")),
    ("gemini", "Gemini", 0xFF222436, "https://gemini.google.com/app", None, None),
    ("copilot", "Copilot", 0xFFF4F4F8, "https://copilot.microsoft.com/", Some("Copilot"), Some("Microsoft.Copilot_")),
    ("perplexity", "Perplexity", 0xFF1C707C, "https://www.perplexity.ai/", Some("Perplexity"), None),
    ("grok", "Grok", 0xFF0E0E10, "https://grok.com/", None, None),
    ("deepseek", "DeepSeek", 0xFF4D6BFE, "https://chat.deepseek.com/", None, None),
    ("metaai", "Meta AI", 0xFFF6F7FA, "https://www.meta.ai/", None, None),
    ("mistral", "Le Chat", 0xFF1C1814, "https://chat.mistral.ai/chat", None, None),
    ("notebooklm", "NotebookLM", 0xFF282A2E, "https://notebooklm.google.com/", None, None),
];

fn built_in(id: &str) -> Option<AiEntry> {
    BUILT_IN.iter().find(|b| b.0 == id).map(|b| AiEntry { id: b.0.into(), name: b.1.into(), back: b.2, home: b.3.into(), app: b.4, prefix: b.5 })
}

/// The user's list: ai-apps.txt (an id per line, or custom<TAB>id<TAB>name<TAB>url); the default one first.
fn ai_list() -> Vec<AiEntry> {
    let text = share_read("ai-apps.txt");
    let mut l: Vec<AiEntry> = vec![];
    if text.is_empty() && !share_dir().join("ai-apps.txt").exists() {
        l.extend(BUILT_IN.iter().filter_map(|b| built_in(b.0)));
    } else {
        for line in text.lines() {
            let p: Vec<&str> = line.split('\t').collect();
            let e = if p.len() >= 4 && p[0] == "custom" { custom(p[1], p[2], p[3]) } else { built_in(line.trim()) };
            if let Some(e) = e {
                if l.len() < 20 && !l.iter().any(|x| x.id == e.id) {
                    l.push(e);
                }
            }
        }
    }
    let def = crate::app().cfg.os("ai-default", "claude");
    if let Some(i) = l.iter().position(|e| e.id == def) {
        let e = l.remove(i);
        l.insert(0, e);
    }
    l
}

/// A user's own assistant; {q} in the address marks where a prompt goes. Only web addresses.
fn custom(id: &str, name: &str, url: &str) -> Option<AiEntry> {
    let (url, name) = (url.trim(), name.trim());
    let scheme = if url.starts_with("https://") { 8 } else if url.starts_with("http://") { 7 } else { return None };
    if name.is_empty() || url.len() <= scheme {
        return None;
    }
    let home = if url.contains("{q}") { url[..url[scheme..].find(['/', '?', '#']).map_or(url.len(), |i| scheme + i)].to_string() + "/" } else { url.to_string() };
    Some(AiEntry { id: id.into(), name: name.into(), home, app: None, prefix: None, back: 0xFF5E5CE6 })
}

/// The AppUserModelID of the assistant's installed desktop app (web-app shortcuts are left out).
fn app_id(name: Option<&str>, prefix: Option<&str>) -> Option<String> {
    if name.is_none() && prefix.is_none() {
        return None;
    }
    unsafe {
        let folder: IShellItem = SHGetKnownFolderItem(&FOLDERID_AppsFolder, KF_FLAG_DEFAULT, None).ok()?;
        let list: IEnumShellItems = folder.BindToHandler(None, &BHID_EnumItems).ok()?;
        let take = |s: windows::core::PWSTR| {
            let t = s.to_string().unwrap_or_default();
            CoTaskMemFree(Some(s.0 as _));
            t
        };
        let mut by_prefix = None;
        loop {
            let mut item = [None];
            let mut n = 0u32;
            if list.Next(&mut item, Some(&mut n)).is_err() || n == 0 {
                break;
            }
            let Some(it) = item[0].take() else { break };
            let Ok(id) = it.GetDisplayName(SIGDN_PARENTRELATIVEPARSING).map(take) else { continue };
            let title = it.GetDisplayName(SIGDN_NORMALDISPLAY).map(take).unwrap_or_default();
            // Chromium web apps carry "_crx_" or an "App" id with a 32-letter extension id
            let web = id.starts_with("http") || id.contains("_crx_") || id.contains("._crx");
            if !web && name.map_or(false, |n| title.eq_ignore_ascii_case(n)) {
                return Some(id);
            }
            if by_prefix.is_none() && prefix.map_or(false, |p| id.to_lowercase().starts_with(&p.to_lowercase())) {
                by_prefix = Some(id);
            }
        }
        by_prefix
    }
}

fn ai_open(e: AiEntry) {
    std::thread::spawn(move || {
        unsafe {
            let _ = CoInitializeEx(None, COINIT_APARTMENTTHREADED);
        }
        let app = app_id(e.app, e.prefix);
        crate::util::log(&format!("AI app open {} ({})", e.id, app.as_deref().unwrap_or("web")));
        match app {
            Some(a) => crate::sys::shell_open(&format!("shell:AppsFolder\\{a}")),
            None => crate::sys::shell_open(&e.home),
        }
        unsafe { CoUninitialize() }
    });
}

struct Ai {
    hits: Hits,
}
impl Card for Ai {
    fn id(&self) -> &'static str {
        "aiapps"
    }
    fn title(&self) -> String {
        "AI apps".into()
    }
    fn sizes(&self) -> &'static [TileSize] {
        &[TileSize::Small, TileSize::Medium, TileSize::Large]
    }
    fn draw(&mut self, g: &mut Gfx, r: Rf, size: TileSize, ctx: &CardCtx) {
        let list = ai_list();
        self.hits.clear();
        let mut u = Ui { g, r, s: ctx.s };
        let s = ctx.s;
        u.header("AI apps", INDIGO);
        let (x, w) = (u.left(), u.inner());
        if list.is_empty() {
            u.text("Add an assistant in Settings > Widgets", x, r.1 + 40.0 * s, w, 20.0 * s, 12.0, false, 0, SECONDARY);
            return;
        }
        let (cols, rows) = match size {
            TileSize::Small => (2, 1),
            TileSize::Medium => (5, 1),
            TileSize::Large => (5, ((r.3 - 30.0 * s) / (66.0 * s)).max(1.0) as usize),
        };
        let cell = w / cols as f32;
        let d = (40.0 * s).min(cell - 8.0 * s);
        for (i, e) in list.iter().take(cols * rows).enumerate() {
            let (cx, y) = (x + (i % cols) as f32 * cell + cell / 2.0, r.1 + 30.0 * s + (i / cols) as f32 * 66.0 * s);
            u.g.fill_round(cx - d / 2.0, y, d, d, d * 0.24, e.back);
            let light = (e.back >> 16 & 0xFF) > 220;
            let letter = e.name.chars().next().map(|c| c.to_uppercase().collect::<String>()).unwrap_or_default();
            u.g.text(&letter, cx - d / 2.0, y, d, d, d * 0.5, true, 1, true, false, if light { 0xFF202024 } else { WHITE });
            u.text(&e.name, cx - cell / 2.0, y + d + 2.0 * s, cell, 16.0 * s, 10.0, false, 1, SECONDARY);
            self.hits.add(i as u32, (cx - cell / 2.0, y, cell, d + 18.0 * s));
        }
    }
    fn click(&mut self, x: f32, y: f32, _r: Rf, _size: TileSize) -> bool {
        let Some((i, _)) = self.hits.at(x, y) else { return false };
        if let Some(e) = ai_list().into_iter().nth(i as usize) {
            ai_open(e);
        }
        true
    }
}

// ---------- Shortcuts: pinned apps and recent files ----------

const MAX_PINS: usize = 7;

fn name_of(p: &str) -> String {
    std::path::Path::new(p).file_stem().map(|s| s.to_string_lossy().into_owned()).unwrap_or_else(|| p.into())
}

/// island-pins (paths separated by '|'); unset: the first apps in the Dock.
fn pins() -> Vec<(String, String)> {
    let cfg = &crate::app().cfg;
    if let Some(v) = cfg.get_opt("island-pins") {
        return v.split('|').map(str::trim).filter(|p| !p.is_empty()).take(MAX_PINS).map(|p| (p.to_string(), name_of(p))).collect();
    }
    cfg.entries.iter().filter(|e| e.section == 0).filter_map(|e| {
        let p = expand_env(&e.target);
        std::path::Path::new(&p).is_file().then(|| (p.clone(), e.label.clone().unwrap_or_else(|| name_of(&p))))
    }).take(MAX_PINS).collect()
}

fn recent() -> Vec<(String, String)> {
    let dir = std::path::PathBuf::from(std::env::var("APPDATA").unwrap_or_default()).join("Microsoft\\Windows\\Recent");
    let Ok(rd) = std::fs::read_dir(dir) else { return vec![] };
    let mut v: Vec<_> = rd.flatten().filter_map(|e| {
        let p = e.path();
        if !p.extension().map_or(false, |x| x.eq_ignore_ascii_case("lnk")) {
            return None;
        }
        let name = name_of(&p.to_string_lossy());
        // folders and shell places have no extension left
        let ext = std::path::Path::new(&name).extension()?.len();
        (ext >= 1).then(|| (e.metadata().and_then(|m| m.modified()).ok(), p.to_string_lossy().into_owned(), name))
    }).collect();
    v.sort_by(|a, b| b.0.cmp(&a.0));
    v.into_iter().take(3).map(|(_, p, n)| (p, n)).collect()
}

struct Launcher {
    hits: Hits,
    pins: Vec<(String, String)>,
    recent: Vec<(String, String)>,
    read: Option<Instant>,
}
impl Card for Launcher {
    fn id(&self) -> &'static str {
        "launcher"
    }
    fn title(&self) -> String {
        "Shortcuts".into()
    }
    fn sizes(&self) -> &'static [TileSize] {
        &[TileSize::Medium, TileSize::Large]
    }
    fn draw(&mut self, g: &mut Gfx, r: Rf, size: TileSize, ctx: &CardCtx) {
        if self.read.map_or(true, |t| t.elapsed() > Duration::from_secs(10)) {
            self.pins = pins();
            self.recent = recent();
            self.read = Some(Instant::now());
        }
        self.hits.clear();
        let mut u = Ui { g, r, s: ctx.s };
        let s = ctx.s;
        u.header("Shortcuts", BLUE);
        let (x, w) = (u.left(), u.inner());
        let cell = w / MAX_PINS as f32;
        let d = (34.0 * s).min(cell - 6.0 * s);
        let x0 = x + (MAX_PINS - self.pins.len().min(MAX_PINS)) as f32 * cell / 2.0;
        let y = r.1 + if size == TileSize::Large { 32.0 } else { 40.0 } * s;
        for (i, (p, n)) in self.pins.iter().enumerate() {
            let px = x0 + i as f32 * cell + (cell - d) / 2.0;
            icon(&mut u, p, n, px, y, d, BLUE);
            self.hits.add(i as u32, (px, y, d, d));
        }
        if size == TileSize::Large {
            let mut y = y + d + 12.0 * s;
            for (i, (p, n)) in self.recent.iter().enumerate() {
                icon(&mut u, p, n, x, y + 4.0 * s, 18.0 * s, TEAL);
                u.text(n, x + 26.0 * s, y, w - 26.0 * s, 26.0 * s, 12.0, false, 0, WHITE);
                self.hits.add(100 + i as u32, (x, y, w, 26.0 * s));
                y += 26.0 * s;
            }
        }
    }
    fn click(&mut self, x: f32, y: f32, _r: Rf, _size: TileSize) -> bool {
        let Some((i, _)) = self.hits.at(x, y) else { return false };
        let t = if i >= 100 { self.recent.get(i as usize - 100) } else { self.pins.get(i as usize) };
        if let Some((p, _)) = t {
            crate::sys::shell_open(p);
        }
        true
    }
}

// ---------- Controls: radios, brightness, volume ----------

#[derive(Clone, Copy, Default)]
struct Ctl {
    wifi: Option<bool>,
    bt: Option<bool>,
    bright: Option<f32>,
    volume: Option<f32>,
}
static CTL: Mutex<(Ctl, Option<Instant>, bool)> = Mutex::new((Ctl { wifi: None, bt: None, bright: None, volume: None }, None, false));

fn ctl_read() -> Ctl {
    let mut c = CTL.lock().unwrap();
    if !c.2 && c.1.map_or(true, |t| t.elapsed() > Duration::from_secs(5)) {
        c.2 = true;
        std::thread::spawn(|| {
            unsafe {
                let _ = CoInitializeEx(None, COINIT_MULTITHREADED);
            }
            let started = Instant::now();
            let v = Ctl {
                wifi: crate::netinfo::radio_on_timeout(true, 2000),
                bt: crate::netinfo::radio_on_timeout(false, 2000),
                bright: crate::status::brightness_ioctl().map(|b| b as f32 / 100.0),
                volume: crate::status::get_volume().map(|v| v.0),
            };
            unsafe { CoUninitialize() }
            let mut c = CTL.lock().unwrap();
            // a click made while we were reading wins
            if c.1.map_or(true, |t| t < started) {
                c.0 = v;
                c.1 = Some(Instant::now());
            }
            c.2 = false;
        });
    }
    c.0
}

struct Controls {
    hits: Hits,
}
impl Card for Controls {
    fn id(&self) -> &'static str {
        "controls"
    }
    fn title(&self) -> String {
        "Controls".into()
    }
    fn sizes(&self) -> &'static [TileSize] {
        &[TileSize::Medium, TileSize::Large]
    }
    fn draw(&mut self, g: &mut Gfx, r: Rf, _size: TileSize, ctx: &CardCtx) {
        let c = ctl_read();
        self.hits.clear();
        let mut u = Ui { g, r, s: ctx.s };
        let s = ctx.s;
        u.header("Controls", ORANGE);
        let (x, w) = (u.left(), u.inner());
        let y = r.1 + 29.0 * s;
        let bw = (w - 8.0 * s) / 2.0;
        for (i, (name, state)) in [("Wi-Fi", c.wifi), ("Bluetooth", c.bt)].iter().enumerate() {
            let px = x + i as f32 * (bw + 8.0 * s);
            u.g.fill_round(px, y, bw, 24.0 * s, 12.0 * s, if *state == Some(true) { BLUE } else { BUTTON });
            u.text(name, px, y, bw, 24.0 * s, 11.0, false, 1, if state.is_some() { WHITE } else { SECONDARY });
            if state.is_some() {
                self.hits.add(i as u32, (px, y, bw, 24.0 * s));
            }
        }
        let mut y = y + 30.0 * s;
        for (id, name, v) in [(10u32, "Brightness", c.bright), (11, "Volume", c.volume)] {
            let (bx, w2) = (x + 70.0 * s, w - 70.0 * s);
            u.text(name, x, y, 66.0 * s, 18.0 * s, 10.5, false, 0, SECONDARY);
            u.bar(bx, y + 4.0 * s, w2, 10.0 * s, v.unwrap_or(0.0), WHITE);
            if v.is_some() {
                self.hits.add(id, (bx, y, w2, 18.0 * s));
            }
            y += 19.0 * s;
        }
    }
    fn click(&mut self, x: f32, y: f32, _r: Rf, _size: TileSize) -> bool {
        let Some((id, hr)) = self.hits.at(x, y) else { return false };
        let mut c = CTL.lock().unwrap();
        let f = ((x - hr.0) / hr.2).clamp(0.0, 1.0);
        match id {
            0 | 1 => {
                let wifi = id == 0;
                let slot = if wifi { &mut c.0.wifi } else { &mut c.0.bt };
                if let Some(v) = *slot {
                    *slot = Some(!v);
                    std::thread::spawn(move || crate::netinfo::set_radio(wifi, !v));
                }
            }
            10 => {
                c.0.bright = Some(f);
                crate::status::set_brightness_async((f * 100.0).round() as i32);
            }
            _ => {
                c.0.volume = Some(f);
                crate::status::set_volume(f);
            }
        }
        c.1 = Some(Instant::now());
        true
    }
    fn tick(&mut self) -> bool {
        true
    }
}
