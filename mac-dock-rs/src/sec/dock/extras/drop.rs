//! C# SafeDrop.cs + DockDrop.cs and the dock's drag handlers: an OLE drop target on the dock window (registration can
//! fail without harm; the older WM_DROPFILES path then stays), Explorer's move/copy/link rules for folders, "open with"
//! for apps, the Recycle Bin, pinning, a highlight on the icon that will take the drop and the 600 ms spring-open of an
//! app's window strip.
use crate::dock::Kind;
use crate::gfx::*;
use crate::sys::{hw, hv};
use crate::util::*;
use crate::{app, win};
use std::cell::{Cell, RefCell};
use std::path::{Path, PathBuf};
use std::time::Instant;
use windows::core::{implement, Interface, PCWSTR};
use windows::Win32::Foundation::*;
use windows::Win32::System::Com::*;
use windows::Win32::System::Memory::{GlobalLock, GlobalSize, GlobalUnlock};
use windows::Win32::System::Ole::*;
use windows::Win32::System::SystemServices::MODIFIERKEYS_FLAGS;
use windows::Win32::UI::Shell::*;
use windows::Win32::UI::WindowsAndMessaging::*;

const KEY_SHIFT: u32 = 4;
const KEY_CTRL: u32 = 8;
const KEY_ALT: u32 = 32;

thread_local! {
    static ATTACHED: Cell<isize> = const { Cell::new(0) };
    static HOT: Cell<isize> = const { Cell::new(0) };
    static HOT_AT: Cell<(i32, i32, i32)> = const { Cell::new((0, 0, 0)) };
}

/// Turns the dock into a drop target without ever failing loudly.
pub fn attach() {
    let h = app().dock.hwnd;
    if h.is_invalid() || ATTACHED.with(|a| a.get()) != 0 {
        return;
    }
    unsafe {
        if let Err(e) = OleInitialize(None) {
            log(&format!("DROP off: OLE unavailable {:?}", e));
            return;
        }
        let t: IDropTarget = Target::default().into();
        match RegisterDragDrop(h, &t) {
            Ok(()) => ATTACHED.with(|a| a.set(hv(h))),
            Err(e) => log(&format!("DROP registration failed: {:?}", e)),
        }
    }
}

pub fn detach() {
    let h = ATTACHED.with(|a| a.replace(0));
    if h != 0 {
        unsafe {
            let _ = RevokeDragDrop(hw(h));
        }
    }
    highlight(None);
}

// ---------- DockDrop ----------

/// The exe (and its fixed arguments) behind a dock app, or None when files cannot be handed to it.
pub fn resolve_app(target: &str) -> Option<(String, String)> {
    let t = expand_env(target.trim_matches('"'));
    if !Path::new(&t).is_file() {
        return None;
    }
    let low = t.to_lowercase();
    if low.ends_with(".lnk") {
        unsafe {
            let link: IShellLinkW = CoCreateInstance(&ShellLink, None, CLSCTX_INPROC_SERVER).ok()?;
            let pf: IPersistFile = link.cast().ok()?;
            let wp = wide(&t);
            pf.Load(pw(&wp), STGM_READ).ok()?;
            let mut path = [0u16; 1024];
            link.GetPath(&mut path, std::ptr::null_mut(), 0).ok()?;
            let mut args = [0u16; 2048];
            let _ = link.GetArguments(&mut args);
            let (p, a) = (from_wide(&path), from_wide(&args));
            if p.is_empty() || !Path::new(&p).is_file() {
                return None;
            }
            return Some((p, if a.is_empty() { a } else { a + " " }));
        }
    }
    if low.ends_with(".exe") || low.ends_with(".bat") || low.ends_with(".cmd") {
        return Some((t, String::new()));
    }
    None
}

pub fn can_open_with(target: &str) -> bool {
    resolve_app(target).is_some()
}

pub fn open_with(target: &str, files: &[String]) -> bool {
    let Some((exe, args)) = resolve_app(target) else { return false };
    let list = files.iter().map(|f| format!("\"{}\"", f)).collect::<Vec<_>>().join(" ");
    let params = args + &list;
    let dir = files.first().and_then(|f| Path::new(f).parent()).map(|p| p.to_string_lossy().to_string()).unwrap_or_default();
    // ShellExecute can block for a second or more: never on the UI thread
    std::thread::spawn(move || unsafe {
        let _ = CoInitializeEx(None, COINIT_APARTMENTTHREADED);
        let (e, p, d, v) = (wide(&exe), wide(&params), wide(&dir), wide("open"));
        ShellExecuteW(None, pw(&v), pw(&e), pw(&p), pw(&d), SW_SHOWNORMAL);
        CoUninitialize();
    });
    true
}

fn root(p: &str) -> String {
    match Path::new(p).components().next() {
        Some(std::path::Component::Prefix(x)) => x.as_os_str().to_string_lossy().to_uppercase(),
        _ => String::new(),
    }
}

/// Explorer's rule: Shift = move, Ctrl = copy, Ctrl+Shift or Alt = shortcut, otherwise move on the same drive and copy
/// across drives.
pub fn choose(files: &[String], folder: &str, keys: u32, allowed: DROPEFFECT) -> DROPEFFECT {
    if files.is_empty() || !Path::new(folder).is_dir() {
        return DROPEFFECT_NONE;
    }
    let f = folder.trim_end_matches('\\').to_lowercase();
    for s in files {
        // not into itself, a child of itself
        let sp = s.trim_end_matches('\\').to_lowercase();
        if sp == f || f.starts_with(&(sp + "\\")) {
            return DROPEFFECT_NONE;
        }
    }
    let (shift, ctrl, alt) = (keys & KEY_SHIFT != 0, keys & KEY_CTRL != 0, keys & KEY_ALT != 0);
    let want = if (shift && ctrl) || alt {
        DROPEFFECT_LINK
    } else if shift {
        DROPEFFECT_MOVE
    } else if ctrl {
        DROPEFFECT_COPY
    } else if root(&files[0]) == root(folder) {
        DROPEFFECT_MOVE
    } else {
        DROPEFFECT_COPY
    };
    if allowed.0 & want.0 != 0 {
        return want;
    }
    pick(allowed, &[DROPEFFECT_COPY, DROPEFFECT_MOVE, DROPEFFECT_LINK])
}

fn pick(allowed: DROPEFFECT, prefer: &[DROPEFFECT]) -> DROPEFFECT {
    prefer.iter().copied().find(|p| allowed.0 & p.0 != 0).unwrap_or(DROPEFFECT_NONE)
}

/// Runs on its own STA thread so shell progress and conflict dialogs never freeze the dock.
pub fn transfer(files: Vec<String>, folder: String, effect: DROPEFFECT) {
    std::thread::spawn(move || unsafe {
        let _ = CoInitializeEx(None, COINIT_APARTMENTTHREADED);
        if effect == DROPEFFECT_LINK {
            make_links(&files, &folder);
        } else {
            let mut from: Vec<u16> = vec![];
            for f in &files {
                from.extend(f.encode_utf16());
                from.push(0);
            }
            from.push(0);
            let mut to: Vec<u16> = folder.encode_utf16().collect();
            to.extend([0, 0]);
            let mut op = SHFILEOPSTRUCTW {
                wFunc: if effect == DROPEFFECT_MOVE { FO_MOVE } else { FO_COPY },
                pFrom: PCWSTR(from.as_ptr()),
                pTo: PCWSTR(to.as_ptr()),
                fFlags: (FOF_ALLOWUNDO.0 | FOF_NOCONFIRMMKDIR.0) as u16,
                ..Default::default()
            };
            SHFileOperationW(&mut op);
        }
        super::post(super::MSG_REFRESH, 0, 0);
        CoUninitialize();
    });
}

unsafe fn make_links(files: &[String], folder: &str) {
    for f in files {
        let base = Path::new(f.trim_end_matches('\\')).file_name().map(|n| n.to_string_lossy().to_string()).unwrap_or_default();
        let name = format!("{} - Shortcut", base);
        let mut lnk: PathBuf = Path::new(folder).join(format!("{}.lnk", name));
        let mut i = 2;
        while lnk.exists() {
            lnk = Path::new(folder).join(format!("{} ({}).lnk", name, i));
            i += 1;
        }
        let Ok(s) = CoCreateInstance::<_, IShellLinkW>(&ShellLink, None, CLSCTX_INPROC_SERVER) else { return };
        let w = wide(f);
        if s.SetPath(pw(&w)).is_err() {
            continue;
        }
        if let Ok(pf) = s.cast::<IPersistFile>() {
            let l = wide(&lnk.to_string_lossy());
            let _ = pf.Save(pw(&l), true);
        }
    }
}

// ---------- the dock's drag handlers ----------

#[derive(Clone)]
struct Hit {
    key: String,
    kind: Kind,
    target: String,
    exe: String,
    has_windows: bool,
    at: (i32, i32, i32), // screen left, top, size
}

/// The dock item under a screen point.
fn item_at(x: i32, y: i32) -> Option<Hit> {
    let a = app();
    let d = &a.dock;
    if !d.shown {
        return None;
    }
    let mut r = RECT::default();
    unsafe { GetWindowRect(d.hwnd, &mut r).ok()? };
    let gap = 6.0 * a.scale;
    let (fx, fy) = (x as f32, y as f32);
    for it in d.items.iter().filter(|i| !i.leaving) {
        let Some((cx, top, sz)) = d.anchor_for(&|i: &crate::dock::Item| i.key == it.key) else { continue };
        if fx >= cx - sz / 2.0 - gap / 2.0 && fx <= cx + sz / 2.0 + gap / 2.0 && fy >= top - 4.0 && y <= r.bottom {
            return Some(Hit { key: it.key.clone(), kind: it.kind, target: it.target.clone(), exe: it.exe.clone(), has_windows: !it.wins.is_empty(), at: ((cx - sz / 2.0) as i32, top as i32, sz as i32) });
        }
    }
    None
}

fn app_target(h: &Hit) -> &str {
    if h.kind == Kind::Running { &h.exe } else { &h.target }
}

fn is_app(k: Kind) -> bool {
    matches!(k, Kind::App | Kind::Running)
}

fn pins_folders(files: &[String], h: &Hit, keys: u32) -> bool {
    !files.is_empty() && files.iter().all(|f| Path::new(f).is_dir()) && !(h.kind == Kind::Folder && keys & (KEY_SHIFT | KEY_CTRL) != 0)
}

/// The rounded highlight on the icon that will take the drop (a click-through window of its own).
fn highlight(at: Option<(i32, i32, i32)>) {
    let mut h = HOT.with(|c| c.get());
    let Some((x, y, sz)) = at else {
        if h != 0 {
            win::hide(hw(h));
            HOT_AT.with(|c| c.set((0, 0, 0)));
        }
        return;
    };
    if HOT_AT.with(|c| c.replace((x, y, sz))) == (x, y, sz) {
        return;
    }
    if h == 0 {
        h = hv(win::create(super::ID_DROPHOT, true, true, true, true, 0, 0, 10, 10));
        HOT.with(|c| c.set(h));
    }
    let s = app().scale;
    let pad = (5.0 * s).round() as i32;
    let n = sz + 2 * pad;
    let Some(mut g) = Gfx::new(n, n) else { return };
    g.clear(0);
    let r = 12.0 * s;
    g.fill_round(1.0, 1.0, n as f32 - 2.0, n as f32 - 2.0, r, argb(70, 255, 255, 255));
    g.stroke_round(1.0, 1.0, n as f32 - 2.0, n as f32 - 2.0, r, 2.0, argb(190, 255, 255, 255));
    g.present_layered(hw(h), x - pad, y - pad, 255);
    unsafe {
        // directly under the dock window, so it sits on the icon without taking the drag
        let _ = SetWindowPos(hw(h), Some(app().dock.hwnd), x - pad, y - pad, n, n, SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }
}

#[implement(IDropTarget)]
#[derive(Default)]
struct Target {
    files: RefCell<Vec<String>>,
    text: RefCell<Option<String>>,
    rest: RefCell<Option<(String, Instant)>>, // item under the drag and since when
}

fn read_files(o: &IDataObject) -> Vec<String> {
    let mut out = vec![];
    unsafe {
        let f = FORMATETC { cfFormat: 15, ptd: std::ptr::null_mut(), dwAspect: DVASPECT_CONTENT.0, lindex: -1, tymed: TYMED_HGLOBAL.0 as u32 };
        if let Ok(mut m) = o.GetData(&f) {
            let d = HDROP(m.u.hGlobal.0);
            let n = DragQueryFileW(d, 0xFFFF_FFFF, None);
            for i in 0..n {
                let mut buf = [0u16; 1024];
                let l = DragQueryFileW(d, i, Some(&mut buf));
                out.push(String::from_utf16_lossy(&buf[..l as usize]));
            }
            ReleaseStgMedium(&mut m);
        }
    }
    out
}

fn read_text(o: &IDataObject) -> Option<String> {
    unsafe {
        let f = FORMATETC { cfFormat: 13, ptd: std::ptr::null_mut(), dwAspect: DVASPECT_CONTENT.0, lindex: -1, tymed: TYMED_HGLOBAL.0 as u32 };
        let mut m = o.GetData(&f).ok()?;
        let g = m.u.hGlobal;
        let p = GlobalLock(g) as *const u16;
        let mut s = None;
        if !p.is_null() {
            let max = (GlobalSize(g) / 2).min(4096);
            let v = std::slice::from_raw_parts(p, max);
            s = Some(from_wide(v));
            let _ = GlobalUnlock(g);
        }
        ReleaseStgMedium(&mut m);
        s
    }
}

impl Target {
    /// Which effect (cursor) the icon under the drag offers; also tracks the highlight and the hover dwell.
    fn update(&self, keys: u32, pt: &POINTL, effect: *mut DROPEFFECT) {
        if effect.is_null() {
            return;
        }
        let allowed = unsafe { *effect };
        let on = app().cfg.ob("dock-file-drop", true);
        let files = self.files.borrow();
        let hit = if on { item_at(pt.x, pt.y) } else { None };
        let mut eff = DROPEFFECT_NONE;
        let mut hot = None;
        let any = [DROPEFFECT_COPY, DROPEFFECT_LINK, DROPEFFECT_MOVE];
        if !on {
        } else if files.is_empty() {
            if self.text.borrow().is_some() {
                eff = pick(allowed, &any);
            }
        } else if let Some(h) = &hit {
            if h.kind == Kind::Trash {
                eff = pick(allowed, &[DROPEFFECT_MOVE, DROPEFFECT_COPY]);
                hot = Some(h.at);
            } else if pins_folders(&files, h, keys) {
                eff = pick(allowed, &any);
            } else if h.kind == Kind::Folder {
                eff = choose(&files, &expand_env(&h.target), keys, allowed);
                hot = Some(h.at);
            } else if is_app(h.kind) && can_open_with(app_target(h)) {
                eff = pick(allowed, &any);
                hot = Some(h.at);
            } else {
                eff = pick(allowed, &any); // anything else just pins the file
            }
        } else {
            eff = pick(allowed, &any);
        }
        if eff == DROPEFFECT_NONE {
            hot = None;
        }
        unsafe { *effect = eff };
        highlight(hot);
        // a drag resting on an app for ~600 ms springs its window strip open
        let a = app();
        match &hit {
            Some(h) => {
                let mut rest = self.rest.borrow_mut();
                if rest.as_ref().map(|r| r.0 != h.key).unwrap_or(true) {
                    *rest = Some((h.key.clone(), Instant::now()));
                    if a.preview.visible {
                        a.preview.hide();
                    }
                } else if !a.preview.visible && is_app(h.kind) && h.has_windows && rest.as_ref().map(|r| r.1.elapsed().as_millis() >= 600).unwrap_or(false) {
                    a.preview.drag_show(&h.key);
                }
            }
            None => *self.rest.borrow_mut() = None,
        }
    }

    fn leave(&self) {
        *self.rest.borrow_mut() = None;
        highlight(None);
        // the cursor may be moving onto a window preview: the hide timer leaves it alone then
        app().preview.hover_item("");
    }

    fn perform(&self, keys: u32, pt: &POINTL, effect: DROPEFFECT, allowed: DROPEFFECT) {
        let files = self.files.borrow().clone();
        let hit = item_at(pt.x, pt.y);
        let a = app();
        if !files.is_empty() {
            if let Some(h) = &hit {
                if h.kind == Kind::Trash {
                    super::trash::delete(files);
                    return;
                }
                if pins_folders(&files, h, keys) {
                    add_paths(&files);
                    return;
                }
                if h.kind == Kind::Folder {
                    let dest = expand_env(&h.target);
                    let eff = choose(&files, &dest, keys, allowed);
                    if eff != DROPEFFECT_NONE {
                        transfer(files, dest, eff);
                    }
                    return;
                }
                if is_app(h.kind) && can_open_with(app_target(h)) {
                    a.preview.hide();
                    if open_with(app_target(h), &files) && !h.has_windows {
                        if let Some(it) = a.dock.items.iter_mut().find(|i| i.key == h.key) {
                            it.bounce = 0.0;
                            it.launching = true;
                            it.launch_at = unsafe { windows::Win32::System::SystemInformation::GetTickCount64() };
                        }
                        a.dock.dirty();
                    }
                    return;
                }
            }
            if effect != DROPEFFECT_NONE {
                add_paths(&files);
            }
            return;
        }
        if let Some(t) = self.text.borrow().as_deref() {
            add_website(t);
        }
    }
}

fn add_paths(files: &[String]) {
    let a = app();
    for f in files {
        let l = f.to_lowercase();
        let is_app_file = !Path::new(f).is_dir() && (l.ends_with(".exe") || l.ends_with(".lnk"));
        a.cfg.add_pin(f, if is_app_file { 0 } else { 2 });
        a.cfg.reload();
    }
    crate::refresh_windows();
}

fn add_website(text: &str) {
    let url = text.trim();
    let l = url.to_lowercase();
    if !(l.starts_with("http://") || l.starts_with("https://") || l.starts_with("ms-settings:")) || url.contains(['\r', '\n', '|']) {
        return;
    }
    let a = app();
    if a.cfg.entries.iter().any(|e| e.target.eq_ignore_ascii_case(url)) {
        return;
    }
    a.cfg.add_pin(&format!("{} | {}", crate::dock::nice_name(url), url), 2);
    a.cfg.reload();
    crate::refresh_windows();
}

#[allow(non_snake_case)]
impl IDropTarget_Impl for Target_Impl {
    fn DragEnter(&self, data: windows::core::Ref<IDataObject>, keys: MODIFIERKEYS_FLAGS, pt: &POINTL, effect: *mut DROPEFFECT) -> windows::core::Result<()> {
        let o = data.as_ref();
        *self.files.borrow_mut() = o.map(read_files).unwrap_or_default();
        *self.text.borrow_mut() = o.and_then(read_text);
        self.update(keys.0, pt, effect);
        Ok(())
    }
    fn DragOver(&self, keys: MODIFIERKEYS_FLAGS, pt: &POINTL, effect: *mut DROPEFFECT) -> windows::core::Result<()> {
        self.update(keys.0, pt, effect);
        Ok(())
    }
    fn DragLeave(&self) -> windows::core::Result<()> {
        self.leave();
        Ok(())
    }
    fn Drop(&self, data: windows::core::Ref<IDataObject>, keys: MODIFIERKEYS_FLAGS, pt: &POINTL, effect: *mut DROPEFFECT) -> windows::core::Result<()> {
        let o = data.as_ref();
        *self.files.borrow_mut() = o.map(read_files).unwrap_or_default();
        *self.text.borrow_mut() = o.and_then(read_text);
        let allowed = if effect.is_null() { DROPEFFECT_NONE } else { unsafe { *effect } };
        self.update(keys.0, pt, effect);
        let eff = if effect.is_null() { DROPEFFECT_NONE } else { unsafe { *effect } };
        highlight(None);
        *self.rest.borrow_mut() = None;
        // the key state at drop time has no mouse button any more; the modifiers are what matter
        if eff != DROPEFFECT_NONE {
            self.perform(keys.0, pt, eff, allowed);
            // moves are done by the shell operation itself: never let the source delete the originals as well
            if !effect.is_null() && eff == DROPEFFECT_MOVE {
                unsafe { *effect = DROPEFFECT_NONE };
            }
        }
        Ok(())
    }
}
