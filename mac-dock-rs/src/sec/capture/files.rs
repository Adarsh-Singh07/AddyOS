//! File shelf (IslandShelf.cs), drop actions (IslandDropActions.cs), download tracker (IslandDownloads.cs) and the
//! recent-screenshots strip (IslandShare.cs). Originals are only referenced: never moved, changed or deleted.
use super::util::{self, Ev};
use crate::gfx::{Img, Pixels};
use std::cell::RefCell;
use std::collections::{HashMap, HashSet};
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::Mutex;
use std::time::{Duration, Instant, SystemTime};

// ---------- shelf (memory only; empties on restart) ----------

pub struct Item {
    pub path: String,
    pub name: String,
    pub icon: Option<Img>,
}
#[derive(Default)]
pub struct Shelf {
    pub items: Vec<Item>,
    /// First row shown; clamped when drawn.
    pub scroll: usize,
    /// Files being dragged over the island.
    pub drag: Option<Vec<String>>,
    pub over: Option<usize>,
}
thread_local! { pub static SHELF: RefCell<Shelf> = RefCell::new(Shelf::default()); }

pub fn count() -> usize {
    SHELF.with(|s| s.borrow().items.len())
}
pub fn add(files: &[String]) {
    let added: Vec<String> = SHELF.with(|s| {
        let mut s = s.borrow_mut();
        let mut v = vec![];
        for f in files {
            if f.is_empty() || s.items.iter().any(|i| i.path.eq_ignore_ascii_case(f)) {
                continue;
            }
            let t = f.trim_end_matches('\\');
            let name = &t[t.rfind('\\').map(|i| i + 1).unwrap_or(0)..];
            s.items.push(Item { path: f.clone(), name: if name.is_empty() { f.clone() } else { name.into() }, icon: None });
            v.push(f.clone());
        }
        if !v.is_empty() {
            s.scroll = usize::MAX; // newest row
        }
        v
    });
    if added.is_empty() {
        return;
    }
    // Thumbnails come from the shell on a worker: a slow disk must not stall the animation.
    std::thread::spawn(move || unsafe {
        let _ = windows::Win32::System::Com::CoInitializeEx(None, windows::Win32::System::Com::COINIT_APARTMENTTHREADED);
        for p in added {
            let px = util::shell_thumb(&p, 96);
            util::post(Ev::Thumb(format!("shelf|{}", p), px));
        }
        windows::Win32::System::Com::CoUninitialize();
    });
    super::redraw_island();
}
pub fn remove(path: &str) {
    SHELF.with(|s| s.borrow_mut().items.retain(|i| i.path != path));
}
pub fn clear() {
    SHELF.with(|s| s.borrow_mut().items.clear());
}
pub fn paths() -> Vec<String> {
    SHELF.with(|s| s.borrow().items.iter().map(|i| i.path.clone()).collect())
}
/// Drag one item (or all with None) out into another app.
pub fn drag(one: Option<&str>) -> bool {
    let all = match one {
        Some(p) => vec![p.to_string()],
        None => paths(),
    };
    let live: Vec<String> = all.into_iter().filter(|p| Path::new(p).exists()).collect();
    if live.is_empty() {
        if let Some(p) = one {
            remove(p); // the original is gone
        }
        return true;
    }
    DRAGGING.store(true, Ordering::Relaxed);
    util::drag_out(super::msg(), &live);
    DRAGGING.store(false, Ordering::Relaxed);
    true
}
/// Set while our own drag-out runs, so the shelf ignores it.
pub static DRAGGING: AtomicBool = AtomicBool::new(false);

// ---------- drop actions ----------

pub const ACTIONS: [&str; 5] = ["LocalSend", "Zip", "Copy path", "Reduce size", "Convert"];

/// Tiles offered for the files being dragged.
pub fn actions_for(files: &[String]) -> Vec<usize> {
    let mut v = vec![];
    if util::on("island-actions", true) {
        v.extend([0, 1, 2]);
    }
    if super::imaging::accepts(files) {
        if util::on("island-imgreduce", false) {
            v.push(3);
        }
        if util::on("island-imgconvert", false) {
            v.push(4);
        }
    }
    v
}

pub fn run_action(a: usize, files: Vec<String>) {
    match a {
        0 => crate::app().lspick.open(files),
        1 => {
            super::pop("Zipping…", "", 1);
            std::thread::spawn(move || util::post(Ev::Zipped(super::flate::zip_create(&files).map_err(|e| e.to_string()))));
        }
        2 => {
            if util::copy_text(&files.join("\r\n")) {
                let t = if files.len() == 1 { "Path copied".into() } else { format!("{} paths copied", files.len()) };
                super::pop(&t, "", 0);
            } else {
                super::pop("Copy failed", "Clipboard is busy", 2);
            }
        }
        3 => super::imaging::reduce_files(files),
        4 => super::imaging::convert_files(files),
        _ => {}
    }
}

pub fn zipped(r: Result<PathBuf, String>) {
    match r {
        Err(e) => super::pop("Zip failed", &e, 2),
        Ok(p) => {
            crate::util::log(&format!("island zip: made {}", p.display()));
            let s = p.to_string_lossy().into_owned();
            if util::on("island-shelf", true) {
                add(&[s]); // ready to drag out
            }
            let name = p.file_name().map(|n| n.to_string_lossy().into_owned()).unwrap_or_default();
            super::pop("Zipped", &shorten(&name, 24, 14, 8), 0);
        }
    }
}
pub fn shorten(name: &str, max: usize, head: usize, tail: usize) -> String {
    let c: Vec<char> = name.chars().collect();
    if c.len() <= max {
        return name.into();
    }
    format!("{}…{}", c[..head].iter().collect::<String>(), c[c.len() - tail..].iter().collect::<String>())
}

// ---------- watcher thread: downloads and recent screenshots ----------

#[derive(Clone)]
pub struct Download {
    pub path: PathBuf,
    pub name: String,
    pub size: u64,
    /// Bytes per second.
    pub speed: u64,
    pub done: bool,
    changed: Option<Instant>,
    grew: bool,
}
pub struct Shared {
    pub downloads_on: bool,
    pub strip_on: bool,
    /// Folders scanned for screenshots.
    pub strip_dirs: Vec<PathBuf>,
}
pub static CFG: Mutex<Shared> = Mutex::new(Shared { downloads_on: false, strip_on: false, strip_dirs: Vec::new() });
pub static DOWNLOADS: Mutex<Vec<Download>> = Mutex::new(Vec::new());
pub static STRIP: Mutex<Vec<(PathBuf, SystemTime)>> = Mutex::new(Vec::new());

fn is_partial(n: &str) -> bool {
    [".crdownload", ".part", ".tmp", ".partial"].iter().any(|e| n.len() >= e.len() && n.to_ascii_lowercase().ends_with(e))
}
fn clean(p: &str) -> String {
    let stem = &p[..p.rfind('.').unwrap_or(p.len())];
    if stem.starts_with("Unconfirmed ") || p.to_ascii_lowercase().ends_with(".tmp") { "Downloading file".into() } else { stem.into() }
}

#[derive(Default)]
struct Tracker {
    partials: HashMap<String, Download>,
    done: Vec<Download>,
    names: Option<HashSet<String>>,
    shown: String,
}
impl Tracker {
    /// True when what the island shows has changed.
    fn poll(&mut self, folder: &Path) -> bool {
        let now = Instant::now();
        let Ok(dir) = std::fs::read_dir(folder) else { return false };
        let mut current = HashSet::new();
        let mut fresh = vec![];
        for f in dir.flatten() {
            if f.file_type().map(|t| t.is_dir()).unwrap_or(true) {
                continue;
            }
            let name = f.file_name().to_string_lossy().into_owned();
            current.insert(name.clone());
            if !is_partial(&name) {
                if self.names.as_ref().map(|n| !n.contains(&name)).unwrap_or(false) {
                    fresh.push(name);
                }
                continue;
            }
            let Ok(m) = std::fs::metadata(f.path()) else { continue };
            match self.partials.get_mut(&name) {
                None => {
                    let young = |t: std::io::Result<SystemTime>| t.ok().and_then(|t| t.elapsed().ok()).map(|d| d.as_secs() < 30).unwrap_or(false);
                    let recent = young(m.modified()) || young(m.created());
                    self.partials.insert(name.clone(), Download { path: f.path(), name: clean(&name), size: m.len(), speed: 0, done: false, changed: recent.then_some(now), grew: false });
                }
                Some(d) => {
                    if m.len() != d.size {
                        d.speed = m.len().saturating_sub(d.size);
                        d.size = m.len();
                        d.changed = Some(now);
                        d.grew = true;
                    } else {
                        d.speed = 0;
                    }
                }
            }
        }
        // A partial file that vanished either became the finished file or was cancelled.
        let gone: Vec<String> = self.partials.keys().filter(|k| !current.contains(*k)).cloned().collect();
        for key in gone {
            let d = self.partials.remove(&key).unwrap();
            if key.to_ascii_lowercase().ends_with(".tmp") && !d.grew {
                continue;
            }
            let stem = key[..key.rfind('.').unwrap_or(key.len())].to_string();
            let mut last = fresh.contains(&stem).then(|| stem.clone());
            if last.is_none() && fresh.len() == 1 {
                last = Some(fresh[0].clone());
            }
            if last.is_none() && current.contains(&stem) && std::fs::metadata(folder.join(&stem)).map(|m| m.len() > 0).unwrap_or(false) {
                last = Some(stem); // Firefox's placeholder
            }
            let Some(last) = last else { continue };
            fresh.retain(|f| *f != last);
            let path = folder.join(&last);
            let size = std::fs::metadata(&path).map(|m| m.len()).unwrap_or(0);
            self.done.retain(|x| x.path != path);
            self.done.insert(0, Download { path: path.clone(), name: last, size, speed: 0, done: true, changed: Some(now), grew: false });
            util::post(Ev::Downloaded(path.to_string_lossy().into_owned()));
        }
        self.names = Some(current);
        self.done.retain(|x| x.changed.map(|c| c.elapsed().as_secs() <= 120).unwrap_or(false) && x.path.exists());
        let mut list: Vec<Download> = self
            .partials
            .iter()
            .filter(|(k, d)| {
                let age = d.changed.map(|c| c.elapsed().as_secs()).unwrap_or(u64::MAX);
                if k.to_ascii_lowercase().ends_with(".tmp") { d.grew && age < 10 } else { age < 60 }
            })
            .map(|(_, d)| d.clone())
            .collect();
        list.extend(self.done.iter().cloned());
        self.publish(list)
    }
    fn publish(&mut self, list: Vec<Download>) -> bool {
        let s: String = list.iter().map(|d| format!("{}{}{}|", d.path.display(), d.done, d.size)).collect();
        *DOWNLOADS.lock().unwrap() = list;
        if s == self.shown {
            return false;
        }
        self.shown = s;
        true
    }
}

fn scan_strip(dirs: &[PathBuf]) -> bool {
    let mut found: Vec<(PathBuf, SystemTime)> = vec![];
    let mut seen = HashSet::new();
    for d in dirs {
        if !seen.insert(d.to_string_lossy().to_lowercase()) {
            continue;
        }
        for f in std::fs::read_dir(d).into_iter().flatten().flatten() {
            let p = f.path();
            if p.extension().map(|e| e.eq_ignore_ascii_case("png") || e.eq_ignore_ascii_case("jpg")).unwrap_or(false) {
                if let Ok(t) = f.metadata().and_then(|m| m.modified()) {
                    found.push((p, t));
                }
            }
        }
    }
    found.sort_by(|a, b| b.1.cmp(&a.1));
    found.truncate(4);
    let old = STRIP.lock().unwrap().clone();
    if old == found {
        return false;
    }
    for f in found.iter().filter(|f| !old.contains(f)) {
        let key = f.0.to_string_lossy().into_owned();
        let px: Option<Pixels> = util::shell_thumb(&key, 192);
        util::post(Ev::Thumb(format!("strip|{}", key), px));
    }
    *STRIP.lock().unwrap() = found;
    true
}

pub fn start_watcher() {
    std::thread::spawn(|| unsafe {
        let _ = windows::Win32::System::Com::CoInitializeEx(None, windows::Win32::System::Com::COINIT_APARTMENTTHREADED);
        let folder = util::downloads();
        let mut t = Tracker::default();
        let mut strip_at: Option<Instant> = None;
        loop {
            let (dl, strip, dirs) = {
                let c = CFG.lock().unwrap();
                (c.downloads_on, c.strip_on, c.strip_dirs.clone())
            };
            let mut changed = false;
            if dl {
                changed |= t.poll(&folder);
            } else if t.names.is_some() || !t.shown.is_empty() {
                t = Tracker::default();
                DOWNLOADS.lock().unwrap().clear();
                changed = true;
            }
            if strip && strip_at.map(|a| a.elapsed().as_secs() >= 10).unwrap_or(true) {
                strip_at = Some(Instant::now());
                changed |= scan_strip(&dirs);
            }
            if changed {
                util::post(Ev::Redraw);
            }
            std::thread::sleep(Duration::from_millis(1000));
        }
    });
}

pub fn bytes(n: u64) -> String {
    let n = n as f64;
    if n >= (1u64 << 30) as f64 {
        format!("{:.1} GB", n / (1u64 << 30) as f64)
    } else if n >= (1u64 << 20) as f64 {
        format!("{:.1} MB", n / (1u64 << 20) as f64)
    } else {
        format!("{:.0} KB", n / 1024.0)
    }
}
/// Finished: opens the file. Still downloading: shows the folder.
pub fn open_download(d: &Download) {
    let t = if d.done && d.path.exists() { d.path.clone() } else { util::downloads() };
    crate::sys::shell_open(&t.to_string_lossy());
}
