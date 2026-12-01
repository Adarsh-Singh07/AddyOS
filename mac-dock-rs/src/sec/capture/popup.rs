//! Finished-capture actions, the small popup holding them (C# CaptureActions.cs / CaptureCard) and the top-centre label.
use super::shot::{self, Pic, Shot};
use super::util;
use crate::gfx::*;
use std::cell::RefCell;
use std::path::PathBuf;
use std::sync::atomic::{AtomicBool, Ordering};
use std::time::Instant;
use windows::Win32::Foundation::*;
use windows::Win32::Graphics::Gdi::{ClientToScreen, ScreenToClient};
use windows::Win32::UI::Input::KeyboardAndMouse::*;
use windows::Win32::UI::WindowsAndMessaging::*;

#[derive(Clone, Copy, PartialEq, Debug)]
pub enum Action {
    Open,
    Folder,
    Share,
    Copy,
    Delete,
    CopyFile,
    CopyImage,
    OpenWith,
    Back,
}
pub const SAVED: &[Action] = &[Action::Open, Action::Folder, Action::Share, Action::Copy, Action::Delete];
pub const SAVED_NO_SHARE: &[Action] = &[Action::Open, Action::Folder, Action::Copy, Action::Delete];
pub const UNSAVED: &[Action] = &[Action::Open, Action::Share, Action::Copy];
pub const UNSAVED_NO_SHARE: &[Action] = &[Action::Open, Action::Copy];

pub fn row(saved: bool) -> &'static [Action] {
    match (saved, util::on("island-share", true)) {
        (true, true) => SAVED,
        (true, false) => SAVED_NO_SHARE,
        (false, true) => UNSAVED,
        (false, false) => UNSAVED_NO_SHARE,
    }
}

static ARMED: std::sync::Mutex<Option<(PathBuf, Instant)>> = std::sync::Mutex::new(None);
/// Delete was clicked once for this file.
pub fn armed(path: Option<&PathBuf>) -> bool {
    match (ARMED.lock().unwrap().as_ref(), path) {
        (Some((p, at)), Some(q)) => p == q && at.elapsed().as_secs_f32() < 4.0,
        _ => false,
    }
}
pub fn is_image(path: &std::path::Path) -> bool {
    path.extension().map(|e| ["png", "jpg", "jpeg", "bmp", "gif"].iter().any(|x| e.eq_ignore_ascii_case(x))).unwrap_or(false)
}
fn fallbacks(path: Option<&PathBuf>) -> &'static [Action] {
    if path.map(|p| is_image(p)).unwrap_or(false) {
        &[Action::CopyFile, Action::CopyImage, Action::OpenWith, Action::Back]
    } else {
        &[Action::CopyFile, Action::OpenWith, Action::Back]
    }
}
pub fn label(a: Action, path: Option<&PathBuf>) -> &'static str {
    match a {
        Action::Open => "Open",
        Action::Folder => "Folder",
        Action::Share => "Share",
        Action::Copy => "Copy",
        Action::Delete => if armed(path) { "Confirm" } else { "Delete" },
        Action::CopyFile => "Copy file",
        Action::CopyImage => "Copy image",
        Action::OpenWith => "Open with",
        Action::Back => "Back",
    }
}

fn copy(path: &PathBuf, image: bool, file: bool) {
    let px = (image && is_image(path)).then(|| Pixels::from_file(&path.to_string_lossy())).flatten();
    let files = if file { vec![path.to_string_lossy().into_owned()] } else { vec![] };
    if util::copy(px.as_ref().map(|p| (p.w, p.h, &p.bgra[..])), &files) {
        super::toast("Copied");
    } else {
        super::toast("Couldn't copy that file");
    }
}

/// Runs one action on a file (UI thread). True when the surface showing the row should close.
pub fn run(a: Action, path: &PathBuf) -> bool {
    shot::wait_saved(path);
    if !path.exists() {
        super::toast("That file is no longer there");
        return true;
    }
    match a {
        Action::Open => crate::sys::shell_open(&path.to_string_lossy()),
        Action::Folder => util::show_in_folder(path.to_string_lossy().into_owned()),
        // The Windows share sheet needs a Cargo feature (see hook requests): offer the C# fallback row.
        Action::Share => show_file(path.clone(), true, false),
        Action::Copy => {
            copy(path, true, true);
            return false;
        }
        Action::CopyImage => copy(path, true, false),
        Action::CopyFile => copy(path, false, true),
        Action::OpenWith => util::open_with(path.to_string_lossy().into_owned()),
        Action::Delete => {
            if !armed(Some(path)) {
                *ARMED.lock().unwrap() = Some((path.clone(), Instant::now()));
                return false;
            }
            *ARMED.lock().unwrap() = None;
            util::recycle(path.to_string_lossy().into_owned());
        }
        Action::Back => return false,
    }
    true
}

/// Line icon centred on (cx, cy), about 18 x 18 at s = 1.
pub fn glyph(g: &mut Gfx, a: Action, cx: f32, cy: f32, s: f32, c: u32) {
    let p = |v: &[(f32, f32)]| v.iter().map(|&(x, y)| (cx + x * s, cy + y * s)).collect::<Vec<_>>();
    let w = 1.6 * s;
    let mut line = |g: &mut Gfx, v: &[(f32, f32)]| g.polyline(&p(v), w, c);
    match a {
        Action::Open => {
            line(g, &[(-1., -6.), (-7., -6.), (-7., 7.), (6., 7.), (6., 1.)]);
            line(g, &[(-1., 1.), (7., -7.)]);
            line(g, &[(2., -7.), (7., -7.), (7., -2.)]);
        }
        Action::Folder => line(g, &[(-8., -6.), (-3., -6.), (-1., -3.), (8., -3.), (8., 6.), (-8., 6.), (-8., -6.)]),
        Action::Share | Action::OpenWith => {
            line(g, &[(-3., -2.), (-6., -2.), (-6., 8.), (6., 8.), (6., -2.), (3., -2.)]);
            line(g, &[(0., 3.), (0., -8.)]);
            line(g, &[(-3.5, -4.5), (0., -8.), (3.5, -4.5)]);
        }
        Action::Copy | Action::CopyFile | Action::CopyImage => {
            line(g, &[(-3., -3.), (7., -3.), (7., 8.), (-3., 8.), (-3., -3.)]);
            line(g, &[(-6., 4.), (-7., 4.), (-7., -8.), (3., -8.), (3., -6.)]);
        }
        Action::Delete => {
            line(g, &[(-7., -5.), (7., -5.)]);
            line(g, &[(-2.5, -5.), (-2.5, -8.), (2.5, -8.), (2.5, -5.)]);
            line(g, &[(-5., -5.), (-4., 8.), (4., 8.), (5., -5.)]);
        }
        Action::Back => line(g, &[(2., -6.), (-4., 0.), (2., 6.)]),
    }
}
pub fn ink(a: Action, path: Option<&PathBuf>) -> u32 {
    if a == Action::Delete && !armed(path) { argb(255, 255, 105, 97) } else { 0xFFFFFFFF }
}
pub fn plate(a: Action, path: Option<&PathBuf>, hot: bool) -> u32 {
    if a == Action::Delete && armed(path) {
        return argb(if hot { 255 } else { 235 }, 255, 59, 48);
    }
    argb(if hot { 70 } else { 32 }, 255, 255, 255)
}

/// The picture letterboxed into `w` x `h` (premultiplied).
pub fn fit_pixels(src: &Pixels, w: i32, h: i32) -> Option<Img> {
    let img = Img::from_pixels(Pixels { w: src.w, h: src.h, bgra: src.bgra.clone() })?;
    let mut g = Gfx::new(w, h)?;
    g.clear(argb(255, 18, 18, 20));
    let k = (w as f32 / src.w as f32).min(h as f32 / src.h as f32).min(1.0);
    let (dw, dh) = ((src.w as f32 * k).round().max(1.0), (src.h as f32 * k).round().max(1.0));
    g.image(&img, ((w as f32 - dw) / 2.0).floor(), ((h as f32 - dh) / 2.0).floor(), dw, dh, 1.0);
    Img::from_gfx(&g)
}
pub fn pic_pixels(p: &Pic) -> Pixels {
    Pixels { w: p.w, h: p.h, bgra: p.px.clone() }
}

// ---------- the popup ----------

struct Card {
    hwnd: HWND,
    thumb: Option<Img>,
    unsaved: Option<Shot>,
    shot: Option<Shot>,
    path: Option<PathBuf>,
    fallback: bool,
    slide: bool,
    s: f32,
    w: i32,
    thumb_h: i32,
    title_h: i32,
    row_h: i32,
    home: (i32, i32),
    from_x: i32,
    x: i32,
    life: f32,
    born: Instant,
    last: Instant,
    over: i32,
    down: Option<(i32, i32)>,
    dragging: bool,
}

thread_local! { static CARD: RefCell<Option<Card>> = RefCell::new(None); }
const T_LIFE: usize = 1;
static SLIDING: AtomicBool = AtomicBool::new(false);
const WM_FRAME: u32 = WM_APP + 62;

fn with<R>(f: impl FnOnce(&mut Card) -> R) -> Option<R> {
    CARD.with(|c| c.try_borrow_mut().ok().and_then(|mut c| c.as_mut().map(f)))
}

pub fn close() {
    let h = CARD.with(|c| c.borrow_mut().take().map(|c| c.hwnd));
    if let Some(h) = h {
        unsafe {
            let _ = DestroyWindow(h);
        }
    }
}

/// Right after a screenshot.
pub fn show_shot(shot: Shot) {
    let (_, wa, sc) = shot::monitor_at(POINT { x: (shot.area.left + shot.area.right) / 2, y: (shot.area.top + shot.area.bottom) / 2 });
    open(wa, sc, true, None, false, Some(shot));
}

/// For a file already on disk (a recording, or a click on a recent screenshot).
pub fn show_file(file: PathBuf, fallback: bool, corner: bool) {
    let (_, wa, sc) = if corner { shot::primary() } else { shot::monitor_at(shot::cursor()) };
    open(wa, sc, corner, Some(file.clone()), fallback, None);
    // thumbnail off the UI thread (shell thumbnails for videos)
    std::thread::spawn(move || {
        unsafe {
            let _ = windows::Win32::System::Com::CoInitializeEx(None, windows::Win32::System::Com::COINIT_APARTMENTTHREADED);
        }
        shot::wait_saved(&file);
        let key = file.to_string_lossy().into_owned();
        let px = if is_image(&file) { Pixels::from_file(&key) } else { util::shell_thumb(&key, 512) };
        util::post(util::Ev::Thumb(format!("popup|{}", key), px));
    });
}

pub fn thumb_arrived(path: &str, px: Option<Pixels>) {
    let Some(px) = px else { return };
    if with(|c| {
        if c.path.as_ref().map(|p| p.to_string_lossy() == path).unwrap_or(false) {
            c.thumb = fit_pixels(&px, c.w, c.thumb_h);
            true
        } else {
            false
        }
    }) == Some(true)
    {
        draw();
    }
}

fn open(wa: RECT, sc: f32, corner: bool, path: Option<PathBuf>, fallback: bool, shot: Option<Shot>) {
    close();
    let w = (320.0 * sc) as i32;
    let (thumb_h, title_h, row_h) = ((164.0 * sc) as i32, (28.0 * sc) as i32, (62.0 * sc) as i32);
    let h = thumb_h + title_h + row_h;
    let m = (16.0 * sc) as i32;
    let home = if corner {
        (wa.right - w - m, wa.bottom - h - m)
    } else {
        let c = shot::cursor();
        ((c.x - w / 2).min(wa.right - w - m).max(wa.left + m), (c.y + m).min(wa.bottom - h - m).max(wa.top + m))
    };
    let slide = corner && !crate::app().cfg.s.reduce_motion;
    let x = if slide { wa.right + 4 } else { home.0 };
    let hwnd = crate::win::create(super::ID_POPUP, true, true, true, false, x, home.1, w, h);
    let mut card = Card { hwnd, thumb: None, unsaved: None, shot: None, path: path.clone(), fallback, slide, s: sc, w, thumb_h, title_h, row_h, home, from_x: wa.right + 4, x, life: if corner { 8.0 } else { 6.0 }, born: Instant::now(), last: Instant::now(), over: -1, down: None, dragging: false };
    if let Some(s) = shot {
        card.thumb = fit_pixels(&pic_pixels(&s.image), w, thumb_h);
        card.path = s.path.as_ref().map(|p| p.lock().unwrap().clone());
        if s.path.is_none() {
            card.unsaved = Some(s.clone());
        }
        card.shot = Some(s);
    }
    CARD.with(|c| *c.borrow_mut() = Some(card));
    draw();
    crate::win::show_noactivate(hwnd);
    unsafe {
        SetTimer(Some(hwnd), T_LIFE, 50, None);
    }
    if slide && !SLIDING.swap(true, Ordering::SeqCst) {
        // one frame per composition pass, so the slide runs at the monitor's refresh rate
        let h = hwnd.0 as isize;
        std::thread::spawn(move || {
            let start = Instant::now();
            while start.elapsed().as_millis() < 300 {
                unsafe {
                    if windows::Win32::Graphics::Dwm::DwmFlush().is_err() {
                        std::thread::sleep(std::time::Duration::from_millis(8));
                    }
                    let _ = PostMessageW(Some(HWND(h as *mut _)), WM_FRAME, WPARAM(0), LPARAM(0));
                }
            }
            SLIDING.store(false, Ordering::SeqCst);
        });
    }
}

impl Card {
    fn row(&self) -> &'static [Action] {
        if self.fallback { fallbacks(self.path.as_ref()) } else { row(self.unsaved.is_none()) }
    }
    fn button(&self, i: usize, n: usize) -> (i32, i32, i32, i32) {
        let pad = (8.0 * self.s) as i32;
        let w = (self.w - 2 * pad) / n as i32;
        (pad + i as i32 * w, self.thumb_h + self.title_h, w, self.row_h - pad)
    }
    fn close_box(&self) -> (i32, i32, i32) {
        let (d, m) = ((24.0 * self.s) as i32, (8.0 * self.s) as i32);
        (self.w - d - m, m, d)
    }
    fn hit(&self, p: (i32, i32)) -> i32 {
        let (x, y, d) = self.close_box();
        if p.0 >= x && p.0 < x + d && p.1 >= y && p.1 < y + d {
            return -2;
        }
        let n = self.row().len();
        for i in 0..n {
            let (x, y, w, h) = self.button(i, n);
            if p.0 >= x && p.0 < x + w && p.1 >= y && p.1 < y + h {
                return i as i32;
            }
        }
        if p.1 >= 0 && p.1 < self.thumb_h && p.0 >= 0 && p.0 < self.w { -3 } else { -1 }
    }
    /// The file behind the card; a clipboard-only shot is written to the scratch folder when first needed.
    fn file_now(&mut self) -> Option<PathBuf> {
        if self.path.is_none() {
            if let Some(s) = &self.unsaved {
                self.path = write_scratch(&s.image);
            }
        }
        if self.unsaved.is_none() {
            if let Some(p) = self.shot.as_ref().and_then(|s| s.path.as_ref()) {
                let want = p.lock().unwrap().clone();
                shot::wait_saved(&want);
                self.path = Some(p.lock().unwrap().clone()); // changes if the folder refused the write
            }
        }
        self.path.clone()
    }
}

pub fn write_scratch(pic: &Pic) -> Option<PathBuf> {
    let p = shot::new_file(crate::util::data_dir().join("scratch").join("shots"));
    shot::write_png(pic, &p).ok().map(|_| p)
}

fn draw() {
    with(|c| {
        let (w, h) = (c.w, c.thumb_h + c.title_h + c.row_h);
        let s = c.s;
        let Some(mut g) = Gfx::new(w, h) else { return };
        g.fill_round(0.0, 0.0, w as f32, h as f32, 14.0 * s, argb(255, 30, 30, 34));
        if let Some(t) = &c.thumb {
            // the thumbnail's top corners follow the card
            g.clip(0, (14.0 * s) as i32, w, c.thumb_h - (14.0 * s) as i32);
            g.image(t, 0.0, 0.0, w as f32, c.thumb_h as f32, 1.0);
            g.clip((14.0 * s) as i32, 0, w - (28.0 * s) as i32, (14.0 * s) as i32);
            g.image(t, 0.0, 0.0, w as f32, c.thumb_h as f32, 1.0);
            g.unclip();
        }
        let title = c.path.as_ref().and_then(|p| p.file_name()).map(|n| n.to_string_lossy().into_owned()).unwrap_or_else(|| "Copied to clipboard".into());
        g.text(&title, 10.0, c.thumb_h as f32, w as f32 - 20.0, c.title_h as f32, 12.0 * s, false, 1, true, false, 0xFFFFFFFF);
        let row = c.row();
        for (i, &a) in row.iter().enumerate() {
            let (x, y, bw, bh) = c.button(i, row.len());
            let (x, y, bw, bh) = (x as f32, y as f32, bw as f32, bh as f32);
            g.fill_round(x + 3.0 * s, y, bw - 6.0 * s, bh, 10.0 * s, plate(a, c.path.as_ref(), c.over == i as i32));
            let col = ink(a, c.path.as_ref());
            glyph(&mut g, a, x + bw / 2.0, y + bh * 0.36, s, col);
            g.text(label(a, c.path.as_ref()), x, y + bh * 0.58, bw, bh * 0.38, 11.0 * s, false, 1, true, false, col);
        }
        let (x, y, d) = c.close_box();
        let (x, y, d) = (x as f32, y as f32, d as f32);
        g.fill_circle(x + d / 2.0, y + d / 2.0, d / 2.0, argb(if c.over == -2 { 220 } else { 150 }, 0, 0, 0));
        let k = d / 3.0;
        g.line(x + k, y + k, x + d - k, y + d - k, 1.5 * s, 0xFFFFFFFF);
        g.line(x + d - k, y + k, x + k, y + d - k, 1.5 * s, 0xFFFFFFFF);
        g.present_layered(c.hwnd, c.x, c.home.1, 255);
    });
}

pub unsafe fn proc(h: HWND, m: u32, wp: WPARAM, lp: LPARAM) -> LRESULT {
    match m {
        WM_FRAME => {
            let moved = with(|c| {
                if !c.slide || c.x == c.home.0 {
                    return false;
                }
                let k = 1.0 - (1.0 - (c.born.elapsed().as_secs_f32() / 0.26).min(1.0)).powi(3);
                c.x = c.from_x + ((c.home.0 - c.from_x) as f32 * k) as i32;
                true
            });
            if moved == Some(true) {
                with(|c| {
                    let _ = SetWindowPos(c.hwnd, None, c.x, c.home.1, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
                });
            }
        }
        WM_TIMER if wp.0 == T_LIFE => {
            let r = with(|c| {
                let dt = c.last.elapsed().as_secs_f32();
                c.last = Instant::now();
                if c.slide && c.x != c.home.0 && c.born.elapsed().as_millis() >= 300 {
                    c.x = c.home.0;
                }
                let mut p = shot::cursor();
                let _ = ScreenToClient(c.hwnd, &mut p);
                let inside = p.x >= 0 && p.y >= 0 && p.x < c.w && p.y < c.thumb_h + c.title_h + c.row_h;
                if !inside && c.over != -1 {
                    c.over = -1;
                    return (false, true);
                }
                if !inside && !c.dragging && !armed(c.path.as_ref()) {
                    c.life -= dt;
                }
                (c.life <= 0.0, c.over >= 0) // an expired Confirm turns back into Delete
            });
            match r {
                Some((true, _)) => close(),
                Some((_, true)) => draw(),
                _ => {}
            }
        }
        WM_RBUTTONDOWN => close(),
        WM_LBUTTONDOWN => {
            with(|c| {
                c.down = Some(crate::win::lparam_xy(lp));
                c.dragging = false;
            });
            SetCapture(h);
        }
        WM_MOUSEMOVE => {
            let p = crate::win::lparam_xy(lp);
            let held = wp.0 & 1 != 0;
            let r = with(|c| {
                let hit = c.hit(p);
                let changed = hit != c.over;
                c.over = hit;
                let drag = held && !c.dragging && c.down.map(|d| c.hit(d) == -3 && ((p.0 - d.0).abs() >= GetSystemMetrics(SM_CXDRAG) || (p.1 - d.1).abs() >= GetSystemMetrics(SM_CYDRAG))).unwrap_or(false);
                let file = if drag {
                    c.dragging = true;
                    c.file_now().filter(|f| f.exists())
                } else {
                    None
                };
                (changed, file)
            });
            if let Some((changed, file)) = r {
                if changed {
                    draw();
                }
                if let Some(f) = file {
                    let _ = ReleaseCapture();
                    let owner = util::MSG.load(Ordering::Relaxed);
                    util::drag_out(HWND(owner as *mut _), &[f.to_string_lossy().into_owned()]);
                    close();
                }
            }
        }
        WM_SETCURSOR => {
            let mut p = shot::cursor();
            let _ = ScreenToClient(h, &mut p);
            let hand = with(|c| c.hit((p.x, p.y)) != -1) == Some(true);
            SetCursor(LoadCursorW(None, if hand { IDC_HAND } else { IDC_ARROW }).ok());
            return LRESULT(1);
        }
        WM_LBUTTONUP => {
            let _ = ReleaseCapture();
            let p = crate::win::lparam_xy(lp);
            let r = with(|c| {
                let d = c.down.take()?;
                if c.dragging {
                    return None;
                }
                let hit = c.hit(p);
                if hit != c.hit(d) || (hit != -3 && hit != -2 && hit < 0) {
                    return None;
                }
                if hit == -2 {
                    return Some(None);
                }
                let a = if hit == -3 { Action::Open } else { c.row()[hit as usize] };
                if a == Action::Back {
                    c.fallback = false;
                    return None;
                }
                c.life = c.life.max(6.0);
                c.file_now().map(|f| Some((a, f)))
            });
            match r.flatten() {
                Some(None) => close(),
                Some(Some((a, f))) => {
                    let me = h;
                    // Share replaces this popup with the fallback one; only close if it is still ours.
                    if run(a, &f) && with(|c| c.hwnd == me) == Some(true) {
                        close();
                    } else {
                        draw();
                    }
                }
                None => draw(),
            }
        }
        WM_MOUSEACTIVATE => return LRESULT(MA_NOACTIVATE as isize),
        _ => return DefWindowProcW(h, m, wp, lp),
    }
    LRESULT(0)
}

// ---------- small self-closing label at the top centre of the screen ----------

thread_local! { static LABEL: RefCell<Option<HWND>> = RefCell::new(None); }

pub fn label_toast(text: &str) {
    let old = LABEL.with(|l| l.borrow_mut().take());
    let (_, wa, sc) = shot::primary();
    let tw = Gfx::new(8, 8).map(|mut g| g.measure(text, 13.5 * sc, false)).unwrap_or(200.0);
    let w = (tw as i32 + (40.0 * sc) as i32).min((520.0 * sc) as i32).max((200.0 * sc) as i32);
    let h = (34.0 * sc) as i32;
    let hwnd = crate::win::create(super::ID_TOAST, true, true, true, true, 0, 0, w, h);
    if let Some(mut g) = Gfx::new(w, h) {
        g.fill_round(0.0, 0.0, w as f32, h as f32, 10.0 * sc, argb(245, 32, 32, 36));
        g.text(text, 16.0, 0.0, w as f32 - 32.0, h as f32, 13.5 * sc, false, 1, true, false, argb(255, 245, 245, 247));
        g.present_layered(hwnd, wa.left + (wa.right - wa.left - w) / 2, wa.top + (36.0 * sc) as i32, 255);
    }
    crate::win::show_noactivate(hwnd);
    unsafe {
        SetTimer(Some(hwnd), 1, 1800, None);
        if let Some(o) = old {
            let _ = DestroyWindow(o);
        }
    }
    LABEL.with(|l| *l.borrow_mut() = Some(hwnd));
}

pub unsafe fn label_proc(h: HWND, m: u32, wp: WPARAM, lp: LPARAM) -> LRESULT {
    if m == WM_TIMER {
        LABEL.with(|l| {
            let mut l = l.borrow_mut();
            if *l == Some(h) {
                *l = None;
            }
        });
        let _ = DestroyWindow(h);
        return LRESULT(0);
    }
    DefWindowProcW(h, m, wp, lp)
}
