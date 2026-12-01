//! C# IconChoice.cs (per-app icon menu, custom icon files) with the parts of the C# dock it relies on: Pwa.LoadIco and
//! the macOS-style tile a custom icon is put on. The choices themselves live in config.rs (iconchoice.txt).
use crate::gfx::*;
use crate::util::*;
use windows::Win32::UI::WindowsAndMessaging::*;

const FILTER: &str = "Icons and images\0*.ico;*.png;*.jpg;*.jpeg;*.bmp\0All files\0*.*\0\0";

/// The "Icon" block of a context menu (ids 20 to 24, as the dock uses them), for the dock and the Launchpad.
pub fn menu_items(target: &str, label: &str) -> Vec<(u32, String, bool, bool)> {
    let mode = crate::app().cfg.choice_for(target, label).map(|c| c.0.clone());
    let m = mode.as_deref();
    let mut v: Vec<(u32, String, bool, bool)> = vec![
        (19, "Icon".into(), false, false),
        (20, "    Default".into(), true, m.is_none()),
        (21, "    MacDock Icon".into(), true, m == Some("pack")),
        (22, "    Original Icon".into(), true, m == Some("orig")),
        (23, "    Choose Custom Icon...".into(), true, m == Some("custom")),
    ];
    if m.is_some() {
        v.push((24, "    Reset Icon".into(), true, false));
    }
    v
}

/// Handles a menu id from `menu_items`; false = not one of ours.
pub fn apply(id: u32, target: &str, label: &str) -> bool {
    let a = crate::app();
    match id {
        20 | 24 => a.cfg.put_choice(target, label, None),
        21 => a.cfg.put_choice(target, label, Some(("pack", ""))),
        22 => a.cfg.put_choice(target, label, Some(("orig", ""))),
        23 => match crate::settings::pick_file(FILTER) {
            Some(p) => a.cfg.put_choice(target, label, Some(("custom", &p))),
            None => return true,
        },
        _ => return false,
    }
    crate::dock::icons_changed();
    true
}

/// Loads an icon file for the icon workers: pack images as they are; a custom icon (any file outside the icon pack
/// folders) is put on a tile like the C# dock does.
pub fn icon_file(path: &std::path::Path) -> Option<Pixels> {
    let ico = path.extension().map(|x| x.eq_ignore_ascii_case("ico")).unwrap_or(false);
    let parent = path.parent().and_then(|p| p.file_name()).map(|n| n.to_string_lossy().to_lowercase()).unwrap_or_default();
    let s = path.to_string_lossy();
    if parent == "icons" || parent == "dark-icons" {
        return Pixels::from_file(&s);
    }
    let p = if ico { load_ico(&s) } else { Pixels::from_file(&s) }?;
    tile(p)
}

/// The largest image of a .ico file. Web app icons are usually one PNG-compressed 256 px entry, which is decoded
/// directly; otherwise Windows picks the best image for 256 px.
pub fn load_ico(file: &str) -> Option<Pixels> {
    let b = std::fs::read(file).ok()?;
    let u32_at = |i: usize| b.get(i..i + 4).map(|v| u32::from_le_bytes([v[0], v[1], v[2], v[3]]) as usize);
    let n = b.get(4..6).map(|v| u16::from_le_bytes([v[0], v[1]]) as usize)?;
    let (mut best, mut off, mut len) = (0usize, 0usize, 0usize);
    for i in 0..n {
        let e = 6 + 16 * i;
        let size = match b.get(e) {
            Some(0) => 256,
            Some(&s) => s as usize,
            None => break,
        };
        let (Some(l), Some(o)) = (u32_at(e + 8), u32_at(e + 12)) else { break };
        if size < best || l < 8 || o > b.len() || l > b.len() - o || b[o] != 0x89 || b[o + 1] != b'P' {
            continue;
        }
        (best, off, len) = (size, o, l);
    }
    if best >= 128 {
        let dir = data_dir().join("iconcache-v3");
        let _ = std::fs::create_dir_all(&dir);
        let mut h: u64 = 0xcbf29ce484222325;
        for &c in &b[off..off + len] {
            h = (h ^ c as u64).wrapping_mul(0x100000001b3);
        }
        let out = dir.join(format!("ico-{:016x}.png", h));
        if out.exists() || std::fs::write(&out, &b[off..off + len]).is_ok() {
            if let Some(p) = Pixels::from_file(&out.to_string_lossy()) {
                return Some(p);
            }
        }
    }
    unsafe {
        let w = wide(file);
        let h = LoadImageW(None, pw(&w), IMAGE_ICON, 256, 256, LR_LOADFROMFILE).ok()?;
        let r = crate::icons::from_hicon(HICON(h.0));
        let _ = DestroyIcon(HICON(h.0));
        r
    }
}

/// A "full tile" icon: transparent corners and a large, almost solid, roughly square body. Returns (x, y, w, h).
fn full_tile(p: &Pixels) -> Option<(i32, i32, i32, i32)> {
    let a = |x: i32, y: i32| p.bgra[((y * p.w + x) * 4 + 3) as usize];
    let (mut x0, mut y0, mut x1, mut y1) = (p.w, p.h, -1, -1);
    for y in (0..p.h).step_by(2) {
        for x in (0..p.w).step_by(2) {
            if a(x, y) > 100 {
                x0 = x0.min(x);
                y0 = y0.min(y);
                x1 = x1.max(x);
                y1 = y1.max(y);
            }
        }
    }
    if x1 < 0 {
        return None;
    }
    let (bw, bh) = (x1 - x0 + 2, y1 - y0 + 2);
    if (bw as f32) < p.w as f32 * 0.6 || (bh as f32) < p.h as f32 * 0.6 || (bw - bh).abs() as f32 > bw.max(bh) as f32 * 0.06 {
        return None;
    }
    if a(x0, y0) > 100 {
        return None; // the top-left corner of the body must be rounded away
    }
    let (mut solid, mut total) = (0, 0);
    for y in (y0..=y1).step_by(2) {
        for x in (x0..=x1).step_by(2) {
            total += 1;
            if a(x, y) > 200 {
                solid += 1;
            }
        }
    }
    if total == 0 || (solid as f32) < total as f32 * 0.85 {
        return None;
    }
    Some((x0, y0, bw.min(p.w - x0), bh.min(p.h - y0)))
}

fn average_luminance(p: &Pixels) -> f32 {
    let (mut sum, mut n) = (0.0f32, 0);
    for y in 0..16 {
        for x in 0..16 {
            let o = (((y * p.h / 16) * p.w + x * p.w / 16) * 4) as usize;
            let al = p.bgra[o + 3] as f32;
            if al < 40.0 {
                continue;
            }
            let un = |i: usize| (p.bgra[o + i] as f32 / al).min(1.0);
            sum += 0.299 * un(2) + 0.587 * un(1) + 0.114 * un(0);
            n += 1;
        }
    }
    if n == 0 { 0.5 } else { sum / n as f32 }
}

/// Puts the icon on a macOS-style rounded-square tile (C# Tile). Light icons get a dark tile so they stay visible.
pub fn tile(icon: Pixels) -> Option<Pixels> {
    const S: f32 = 256.0;
    let full = full_tile(&icon);
    let lum = average_luminance(&icon);
    let (w, h) = (icon.w, icon.h);
    let img = Img::from_pixels(icon)?;
    let mut g = Gfx::new(S as i32, S as i32)?;
    g.clear(0);
    g.set_fast(false);
    match full {
        // already a full tile: keep its own shape, scaled so the tile fills the slot
        Some((x, y, fw, fh)) => {
            let pad = 2.max(fw / 40);
            let (cx, cy) = ((x - pad).max(0), (y - pad).max(0));
            let (cw, ch) = ((x + fw + pad).min(w) - cx, (y + fh + pad).min(h) - cy);
            g.image_quad_src(&img, [(1.0, 1.0), (S - 1.0, 1.0), (1.0, S - 1.0)], (cx as f32, cy as f32, cw as f32, ch as f32), 1.0);
        }
        None => {
            let (top, bottom) = if lum > 0.72 { (argb(255, 92, 98, 120), argb(255, 40, 43, 58)) } else { (argb(255, 255, 255, 255), argb(255, 205, 211, 224)) };
            let r = S * 0.225;
            g.fill_round_grad(1.5, 1.5, S - 3.0, S - 3.0, r, top, bottom);
            g.stroke_round(1.5, 1.5, S - 3.0, S - 3.0, r, 1.5 * S / 96.0, argb(120, 255, 255, 255));
            let inner = S * 0.66;
            g.image(&img, (S - inner) / 2.0, (S - inner) / 2.0, inner, inner, 1.0);
        }
    }
    Some(g.to_pixels())
}
