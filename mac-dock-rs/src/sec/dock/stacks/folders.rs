//! Dock app folders (C# AppFolders.cs). One dock.txt line each:
//! `Name | appfolder:Label>target<target<...` ('<' and '>' cannot occur in paths).
use crate::config::Config;
use crate::gfx::{argb, Gfx, Img};
use crate::icons::{pack_for, Icons};
use crate::util::expand_env;
use std::cell::RefCell;
use std::collections::HashMap;
use std::rc::Rc;

pub const SCHEME: &str = "appfolder:";
const TILE_PX: i32 = 256;

#[derive(Clone, Debug)]
pub struct Member {
    pub label: Option<String>, // optional custom name
    pub target: String,        // as written in dock.txt (may hold %vars%)
}
impl Member {
    pub fn full(&self) -> String {
        expand_env(&self.target)
    }
    pub fn line(&self) -> String {
        match &self.label {
            Some(l) if !l.is_empty() => format!("{} | {}", l, self.target),
            _ => self.target.clone(),
        }
    }
    /// Name shown in the folder (custom dock name, then the member's label, then the default).
    pub fn display(&self, cfg: &Config) -> String {
        let full = self.full();
        if let Some(n) = cfg.names.get(&full.to_lowercase()) {
            return n.clone();
        }
        match &self.label {
            Some(l) if !l.is_empty() => l.clone(),
            _ => crate::dock::nice_name(&full),
        }
    }
}

pub fn is_app_folder(target: &str) -> bool {
    target.get(..SCHEME.len()).map(|p| p.eq_ignore_ascii_case(SCHEME)).unwrap_or(false)
}

pub fn members(target: &str) -> Vec<Member> {
    if !is_app_folder(target) {
        return vec![];
    }
    target[SCHEME.len()..]
        .split('<')
        .filter(|p| !p.is_empty())
        .map(|p| match p.split_once('>') {
            Some((l, t)) => Member { label: Some(l.trim().to_string()), target: t.trim().to_string() },
            None => Member { label: None, target: p.trim().to_string() },
        })
        .collect()
}

/// A raw dock.txt line split into its name and unexpanded target.
pub fn split(raw: &str) -> Member {
    let line = raw.trim();
    match line.find('|') {
        Some(i) if i > 0 => Member { label: Some(line[..i].trim().to_string()), target: line[i + 1..].trim().trim_matches('"').to_string() },
        _ => Member { label: None, target: line.trim_matches('"').to_string() },
    }
}

pub fn clean_name(name: &str) -> String {
    let n: String = name.chars().map(|c| if matches!(c, '|' | '<' | '>' | '\r' | '\n') { ' ' } else { c }).collect();
    let n = n.trim().trim_start_matches(['#', '@']).trim();
    if n.is_empty() { "Folder".into() } else { n.to_string() }
}

pub fn build(name: &str, list: &[Member]) -> String {
    let parts: Vec<String> = list
        .iter()
        .map(|m| match &m.label {
            Some(l) if !l.is_empty() => format!("{}>{}", l.replace(['<', '>'], " "), m.target),
            _ => m.target.clone(),
        })
        .collect();
    format!("{} | {}{}", clean_name(name), SCHEME, parts.join("<"))
}

pub fn folders_on() -> bool {
    crate::app().cfg.ob("dock-folders", true)
}

// ---------- tile ----------

thread_local! {
    static TILES: RefCell<HashMap<String, (Vec<usize>, Rc<Img>)>> = RefCell::new(HashMap::new());
}

/// Member icons in order; the flag is false while any is still loading.
pub fn member_icons(list: &[Member], icons: &mut Icons, cfg: &Config) -> (Vec<Option<Rc<Img>>>, bool) {
    let mut ready = true;
    let v = list
        .iter()
        .map(|m| {
            let full = m.full();
            let key = format!("t:{}", full.to_lowercase());
            let pack = pack_for(icons, cfg, &full, &m.display(cfg));
            let got = icons.get(&key, &full, pack);
            if got.is_none() {
                ready = false;
            }
            got.or_else(|| icons.logo.clone())
        })
        .collect();
    (v, ready)
}

/// The folder's dock icon: a frosted rounded tile with up to nine member icons. Returns (icon, all loaded).
pub fn tile(target: &str, icons: &mut Icons, cfg: &Config) -> (Option<Rc<Img>>, bool) {
    let list = members(target);
    let (imgs, ready) = member_icons(&list, icons, cfg);
    let sig: Vec<usize> = imgs.iter().take(9).map(|i| i.as_ref().map(|i| Rc::as_ptr(i) as usize).unwrap_or(0)).collect();
    if let Some(hit) = TILES.with(|t| t.borrow().get(target).filter(|e| e.0 == sig).map(|e| e.1.clone())) {
        return (Some(hit), ready);
    }
    match compose(&imgs) {
        Some(img) => {
            TILES.with(|t| t.borrow_mut().insert(target.to_string(), (sig, img.clone())));
            (Some(img), ready)
        }
        None => (icons.logo.clone(), false),
    }
}

fn compose(imgs: &[Option<Rc<Img>>]) -> Option<Rc<Img>> {
    let mut g = Gfx::new(TILE_PX, TILE_PX)?;
    g.clear(0);
    g.set_fast(false);
    let s = TILE_PX as f32;
    let (x, w, r) = (1.5, s - 3.0, s * 0.225);
    g.fill_round_grad(x, x, w, w, r, argb(215, 226, 231, 242), argb(200, 158, 167, 188));
    g.stroke_round(x, x, w, w, r, 1.5, argb(120, 255, 255, 255));
    let pad = s * 0.12;
    let cell = (s - 2.0 * pad) / 3.0;
    let icon = cell * 0.9;
    for (i, img) in imgs.iter().take(9).enumerate() {
        if let Some(img) = img {
            g.image(img, pad + (i % 3) as f32 * cell + (cell - icon) / 2.0, pad + (i / 3) as f32 * cell + (cell - icon) / 2.0, icon, icon, 1.0);
        }
    }
    Img::from_pixels(g.to_pixels()).map(Rc::new)
}

// ---------- editing dock.txt ----------

fn is_item_line(l: &str) -> bool {
    let t = l.trim();
    !(t.is_empty() || t.starts_with('#') || t.starts_with('@') || t == "---" || t == "===")
}

/// Index of the pin line whose expanded target is `target`.
fn find(lines: &[String], target: &str) -> Option<usize> {
    let want = target.to_lowercase();
    lines.iter().position(|l| is_item_line(l) && split(l).full().to_lowercase() == want)
}

fn pinned_in(lines: &[String], m: &Member) -> bool {
    find(lines, &m.full()).is_some()
}

/// Rewrite dock.txt through `change` (false = leave it), then rebuild the dock.
fn edit(change: impl FnOnce(&mut Vec<String>) -> bool) {
    let a = crate::app();
    let path = a.cfg.path("dock.txt");
    match std::fs::read(&path) {
        Ok(b) => {
            let text = String::from_utf8_lossy(&b).trim_start_matches('\u{feff}').to_string();
            let mut lines: Vec<String> = text.lines().map(|l| l.to_string()).collect();
            if change(&mut lines) {
                if let Err(e) = std::fs::write(&path, lines.join("\r\n") + "\r\n") {
                    crate::util::log(&format!("app folder: dock.txt not saved: {}", e));
                }
            }
        }
        Err(e) => crate::util::log(&format!("app folder: dock.txt not read: {}", e)),
    }
    crate::app().cfg.reload();
    crate::refresh_windows();
}

/// Drop one pinned app onto another app or onto a folder.
pub fn combine(dragged: &str, target: &str) {
    edit(|lines| {
        let (Some(from), Some(_)) = (find(lines, dragged), find(lines, target)) else { return false };
        let add = split(&lines[from]);
        lines.remove(from);
        let Some(at) = find(lines, target) else { return false };
        let t = split(&lines[at]);
        let folder = is_app_folder(&t.target);
        let mut list = if folder { members(&t.target) } else { vec![t.clone()] };
        if !list.iter().any(|m| m.full().eq_ignore_ascii_case(&add.full())) {
            list.push(add);
        }
        let name = if folder { t.label.clone().unwrap_or_default() } else { "Folder".into() };
        lines[at] = build(&name, &list);
        true
    });
}

/// The folder goes; its apps take its place in the dock.
pub fn delete(target: &str) {
    edit(|lines| {
        let Some(at) = find(lines, target) else { return false };
        let f = split(&lines.remove(at));
        let mut at = at;
        for m in members(&f.target) {
            if !pinned_in(lines, &m) {
                lines.insert(at, m.line());
                at += 1;
            }
        }
        true
    });
}

/// Remove a dock pin the way the C# dock does: a folder gives its apps back.
pub fn unpin(target: &str) {
    if is_app_folder(target) {
        delete(target);
    } else {
        let a = crate::app();
        a.cfg.remove_pin(target);
        a.cfg.reload();
        crate::refresh_windows();
    }
}

pub fn rename(target: &str) {
    let cur = {
        let a = crate::app();
        a.cfg.entries.iter().find(|e| e.target.eq_ignore_ascii_case(target)).and_then(|e| e.label.clone()).unwrap_or_else(|| "Folder".into())
    };
    let Some(name) = crate::settings::prompt_text("Rename Folder", "Folder name", &cur) else { return };
    edit(|lines| {
        let Some(at) = find(lines, target) else { return false };
        let list = members(&split(&lines[at]).target);
        lines[at] = build(&name, &list);
        true
    });
}

/// Where an app taken out of a folder is pinned again.
pub enum Before {
    AfterFolder,
    End,
    AppsEnd, // before "---"
    Line(String), // before the pin with this target
}

/// Takes one app out of a folder and pins it again. A folder left with one app dissolves. Returns the folder's new
/// (expanded) target, or None when it dissolved.
pub fn take_out(target: &str, index: usize, before: Before) -> Option<String> {
    let mut result = None;
    edit(|lines| {
        let Some(at) = find(lines, target) else { return false };
        let f = split(&lines[at]);
        let mut list = members(&f.target);
        if index >= list.len() {
            return false;
        }
        let m = list.remove(index);
        let mut at = at as isize;
        if list.len() > 1 {
            let line = build(f.label.as_deref().unwrap_or(""), &list);
            result = Some(split(&line).full());
            lines[at as usize] = line;
        } else if list.len() == 1 && !pinned_in(lines, &list[0]) {
            lines[at as usize] = list[0].line();
        } else {
            lines.remove(at as usize);
            at -= 1;
        }
        if pinned_in(lines, &m) {
            return true;
        }
        let after = (at + 1).max(0) as usize;
        let to = match &before {
            Before::AfterFolder => after,
            Before::End => lines.len(),
            Before::AppsEnd => lines.iter().position(|l| l.trim() == "---").unwrap_or(after),
            Before::Line(t) => {
                let t = if t.eq_ignore_ascii_case(target) { result.as_deref().unwrap_or(t) } else { t };
                find(lines, t).unwrap_or(after)
            }
        };
        lines.insert(to.min(lines.len()), m.line());
        true
    });
    result
}

pub fn move_member(target: &str, from: usize, to: usize) -> Option<String> {
    let mut result = Some(target.to_string());
    edit(|lines| {
        let Some(at) = find(lines, target) else { return false };
        let f = split(&lines[at]);
        let mut list = members(&f.target);
        if from >= list.len() {
            return false;
        }
        let m = list.remove(from);
        list.insert(to.min(list.len()), m);
        let line = build(f.label.as_deref().unwrap_or(""), &list);
        result = Some(split(&line).full());
        lines[at] = line;
        true
    });
    result
}

// ---------- menu and launching ----------

/// Context-menu entries of a folder item (ids 60..62, handled by stacks::menu_command).
pub fn menu() -> Vec<(u32, String, bool, bool)> {
    vec![(60, "Open".into(), true, false), (61, "Rename...".into(), true, false), (62, "Delete Folder (keep apps in Dock)".into(), true, false)]
}

/// (exe path, path suffix, package prefix or aumid) of a pin, as the dock matches windows.
fn matcher(t: &str) -> (String, String, String) {
    let l = t.to_lowercase();
    if let Some(rest) = l.strip_prefix("shell:appsfolder\\") {
        if rest.contains("_crx_") {
            return (String::new(), String::new(), format!("aumid:{}", rest));
        }
        if rest.starts_with('{') {
            if let Some(i) = rest.find('}') {
                let tail = rest[i + 1..].trim_start_matches('\\');
                if !tail.is_empty() {
                    return (String::new(), format!("\\{}", tail), String::new());
                }
            }
        }
        if rest.contains(":\\") {
            return (rest.to_string(), String::new(), String::new());
        }
        let pkg = rest.split('!').next().unwrap_or(rest);
        if pkg.contains('_') {
            return (String::new(), String::new(), format!("\\{}_", pkg.split('_').next().unwrap_or(pkg)));
        }
        return (String::new(), format!("\\{}.exe", pkg.rsplit('.').next().unwrap_or(pkg)), String::new());
    }
    if l.ends_with(".lnk") {
        return (lnk_target(t).unwrap_or_default().to_lowercase(), String::new(), String::new());
    }
    if l.ends_with(".exe") {
        return (l, String::new(), String::new());
    }
    (String::new(), String::new(), String::new())
}

fn lnk_target(path: &str) -> Option<String> {
    use windows::Win32::System::Com::*;
    use windows::Win32::UI::Shell::*;
    unsafe {
        let link: IShellLinkW = CoCreateInstance(&ShellLink, None, CLSCTX_INPROC_SERVER).ok()?;
        let pf: IPersistFile = windows::core::Interface::cast(&link).ok()?;
        let w = crate::util::wide(path);
        pf.Load(crate::util::pw(&w), STGM_READ).ok()?;
        let mut buf = [0u16; 1024];
        link.GetPath(&mut buf, std::ptr::null_mut(), 0).ok()?;
        let s = crate::util::from_wide(&buf);
        (!s.is_empty()).then_some(s)
    }
}

/// Click on a member: bring its running window forward, else start it (the folder icon hops).
pub fn launch(folder: &str, index: usize) {
    let Some(m) = members(folder).into_iter().nth(index) else { return };
    let target = m.full();
    let a = crate::app();
    if a.mc.visible {
        a.mc.close();
    }
    if a.lp.visible {
        a.lp.close();
    }
    let (exe, suffix, pkg) = matcher(&target);
    if let Some(w) = a.wins.iter().find(|w| crate::dock::pin_matches(&exe, &suffix, &pkg, w)) {
        crate::sys::activate(w.hwnd);
        return;
    }
    super::shellops::open(&target);
    if let Some(it) = a.dock.items.iter_mut().find(|i| i.target.eq_ignore_ascii_case(folder)) {
        it.bounce = 0.0;
        it.launching = false;
    }
    a.dock.dirty();
}
