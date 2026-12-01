//! C# MinimizedDock.cs: minimized windows as their own Dock tiles. A snapshot is taken as the window minimizes (and of
//! the front window now and then, because Windows often reports a minimize after the window is gone); the tile shows the
//! snapshot fitted and rounded with the app icon at the bottom right.
use crate::gfx::{Gfx, Img, Pixels};
use crate::sys::{hw, hv};
use crate::util::log;
use std::cell::RefCell;
use std::collections::{HashMap, HashSet};
use std::rc::Rc;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{LazyLock, Mutex};
use windows::Win32::Foundation::*;
use windows::Win32::System::Threading::GetCurrentProcessId;
use windows::Win32::UI::WindowsAndMessaging::*;

static ON: AtomicBool = AtomicBool::new(true);
/// hwnd -> (generation, snapshot of at most 160x160)
static SHOTS: LazyLock<Mutex<HashMap<isize, (u64, Pixels)>>> = LazyLock::new(Default::default);
static BUSY: LazyLock<Mutex<HashSet<isize>>> = LazyLock::new(Default::default);
static GEN: std::sync::atomic::AtomicU64 = std::sync::atomic::AtomicU64::new(1);

thread_local! {
    /// composed tiles (UI thread): hwnd -> ((snapshot generation, app icon address), tile)
    static COMPOSED: RefCell<HashMap<isize, ((u64, usize), Rc<Img>)>> = RefCell::new(HashMap::new());
}

pub fn on() -> bool {
    ON.load(Ordering::Relaxed)
}
pub fn set_on(v: bool) {
    ON.store(v, Ordering::Relaxed);
}

/// Snapshot `hwnd` on a worker so a hung app cannot stall the dock. `quiet` = periodic front window snapshot.
pub fn capture(hwnd: isize, quiet: bool) {
    if !BUSY.lock().unwrap().insert(hwnd) {
        return;
    }
    std::thread::spawn(move || {
        let _ = std::panic::catch_unwind(|| grab(hwnd, quiet));
        BUSY.lock().unwrap().remove(&hwnd);
    });
}

fn grab(hwnd: isize, quiet: bool) {
    let note = |m: &str| {
        if !quiet {
            log(m);
        }
    };
    let mut r = RECT::default();
    if unsafe { GetWindowRect(hw(hwnd), &mut r) }.is_err() {
        return;
    }
    let (w, h) = (r.right - r.left, r.bottom - r.top);
    if w < 40 || h < 40 || w > 10000 || h > 10000 {
        note("MINDOCK capture: window already minimized, keeping the last snapshot");
        return;
    }
    let Some(mut full) = Gfx::new(w, h) else { return };
    full.clear(0);
    if !full.print_window(hw(hwnd)) {
        note("MINDOCK capture: PrintWindow failed");
        return;
    }
    let px = full.to_pixels();
    drop(full);
    if blank(&px) {
        note("MINDOCK capture: blank frame"); // already minimized: Windows gave an empty frame
        return;
    }
    let small = px.fit(160);
    note(&format!("MINDOCK capture ok {}x{}", w, h));
    let first = SHOTS.lock().unwrap().insert(hwnd, (GEN.fetch_add(1, Ordering::SeqCst), small)).is_none();
    if quiet {
        if first {
            log(&format!("MINDOCK snapshot of front window {} {}x{}", hwnd, w, h));
        }
    } else {
        super::post(super::MSG_REFRESH, 0, 0);
    }
}

fn blank(p: &Pixels) -> bool {
    let (mut dark, mut n) = (0, 0);
    let (sx, sy) = ((p.w / 8).max(1), (p.h / 8).max(1));
    let mut y = p.h / 8;
    while y < p.h {
        let mut x = p.w / 8;
        while x < p.w {
            let o = ((y * p.w + x) * 4) as usize;
            let c = &p.bgra[o..o + 4];
            n += 1;
            if c[3] == 0 || (c[0] as u32 + c[1] as u32 + c[2] as u32) < 6 {
                dark += 1;
            }
            x += sx;
        }
        y += sy;
    }
    n > 0 && dark == n
}

/// Every 2 s: snapshot the front window if it changed or the last picture is older than 6 s.
pub fn track() {
    thread_local!(static LAST: RefCell<(isize, Option<std::time::Instant>)> = const { RefCell::new((0, None)) });
    if !on() {
        return;
    }
    unsafe {
        let fg = GetForegroundWindow();
        if fg.is_invalid() || IsIconic(fg).as_bool() || !IsWindowVisible(fg).as_bool() {
            return;
        }
        let mut pid = 0u32;
        GetWindowThreadProcessId(fg, Some(&mut pid));
        if pid == GetCurrentProcessId() {
            return;
        }
        let f = hv(fg);
        let due = LAST.with(|l| {
            let mut l = l.borrow_mut();
            if l.0 == f && l.1.map(|t| t.elapsed().as_millis() < 6000).unwrap_or(false) {
                return false;
            }
            *l = (f, Some(std::time::Instant::now()));
            true
        });
        if due {
            capture(f, true);
        }
    }
}

/// The 96 px Dock tile for a minimized window, or None when there is no snapshot (the caller keeps the app icon).
pub fn tile(hwnd: isize, app_icon: Option<&Rc<Img>>) -> Option<Rc<Img>> {
    let shots = SHOTS.lock().unwrap();
    let (gen, shot) = shots.get(&hwnd)?;
    let key = (*gen, app_icon.map(|i| Rc::as_ptr(i) as usize).unwrap_or(0));
    if let Some(t) = COMPOSED.with(|c| c.borrow().get(&hwnd).filter(|(k, _)| *k == key).map(|(_, t)| t.clone())) {
        return Some(t);
    }
    let shot = Img::from_pixels(Pixels { w: shot.w, h: shot.h, bgra: shot.bgra.clone() })?;
    drop(shots);
    const S: f32 = 96.0;
    let sc = ((S - 8.0) / shot.w as f32).min((S - 8.0) / shot.h as f32);
    let (rw, rh) = (shot.w as f32 * sc, shot.h as f32 * sc);
    let (rx, ry) = ((S - rw) / 2.0, (S - rh) / 2.0);
    let mut layer = Gfx::new(96, 96)?;
    layer.clear(0);
    layer.set_fast(false);
    layer.image(&shot, rx, ry, rw, rh, 1.0);
    let mut px = layer.to_pixels();
    round_mask(&mut px, (rx, ry, rw, rh), 6.0);
    let rounded = Img::from_pixels(px)?;
    let mut g = Gfx::new(96, 96)?;
    g.clear(0);
    g.set_fast(false);
    g.blit_exact(&rounded, 0, 0);
    if let Some(i) = app_icon {
        g.image(i, S - 40.0, S - 40.0, 38.0, 38.0, 1.0);
    }
    let t = Rc::new(Img::from_pixels(g.to_pixels())?);
    COMPOSED.with(|c| c.borrow_mut().insert(hwnd, (key, t.clone())));
    Some(t)
}

/// Clear everything outside the rounded rectangle `r` (anti-aliased edge).
fn round_mask(p: &mut Pixels, r: (f32, f32, f32, f32), rad: f32) {
    let (cx, cy, hw_, hh) = (r.0 + r.2 / 2.0, r.1 + r.3 / 2.0, r.2 / 2.0, r.3 / 2.0);
    for y in 0..p.h {
        for x in 0..p.w {
            let qx = (x as f32 + 0.5 - cx).abs() - (hw_ - rad);
            let qy = (y as f32 + 0.5 - cy).abs() - (hh - rad);
            let d = qx.max(0.0).hypot(qy.max(0.0)) + qx.max(qy).min(0.0) - rad;
            let k = (0.5 - d).clamp(0.0, 1.0);
            if k < 1.0 {
                let o = ((y * p.w + x) * 4) as usize;
                for c in &mut p.bgra[o..o + 4] {
                    *c = (*c as f32 * k).round() as u8;
                }
            }
        }
    }
}

/// Forget windows that no longer exist.
pub fn prune() {
    let alive = |h: isize| unsafe { IsWindow(Some(hw(h))).as_bool() };
    SHOTS.lock().unwrap().retain(|h, _| alive(*h));
    COMPOSED.with(|c| c.borrow_mut().retain(|h, _| alive(*h)));
}
