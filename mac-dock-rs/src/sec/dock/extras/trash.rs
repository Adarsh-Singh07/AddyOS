//! C# Trash.cs (Recycle Bin: state, open, undoable delete, empty) and the drawn macOS-style trash can of the C# dock.
use crate::gfx::*;
use crate::util::*;
use windows::core::PCWSTR;
use windows::Win32::System::Com::*;
use windows::Win32::UI::Shell::*;

pub const TARGET: &str = "[trash]";

pub fn is_full() -> bool {
    unsafe {
        let mut i = SHQUERYRBINFO { cbSize: std::mem::size_of::<SHQUERYRBINFO>() as u32, ..Default::default() };
        SHQueryRecycleBinW(PCWSTR::null(), &mut i).is_ok() && i.i64NumItems > 0
    }
}

pub fn is_target(t: &str) -> bool {
    let l = t.to_lowercase();
    l == TARGET || l.starts_with("shell:recyclebinfolder") || l.starts_with("shell:::{645ff040") || l.contains("$recycle.bin")
}

pub fn open() {
    crate::sys::shell_open("shell:RecycleBinFolder");
}

/// Sends files and folders to the Recycle Bin (undoable), showing only error dialogs (and the warning Windows gives
/// when something is too big for the bin). Runs on its own STA thread; the dock refreshes when it is done.
pub fn delete(paths: Vec<String>) {
    std::thread::spawn(move || unsafe {
        let _ = CoInitializeEx(None, COINIT_APARTMENTTHREADED);
        for p in paths {
            if !std::path::Path::new(&p).exists() {
                continue;
            }
            let mut w: Vec<u16> = p.encode_utf16().collect();
            w.push(0);
            w.push(0);
            let flags = FOF_ALLOWUNDO.0 | FOF_NOCONFIRMATION.0 | FOF_SILENT.0 | FOF_WANTNUKEWARNING.0;
            let mut op = SHFILEOPSTRUCTW { wFunc: FO_DELETE, pFrom: PCWSTR(w.as_ptr()), fFlags: flags as u16, ..Default::default() };
            let r = SHFileOperationW(&mut op);
            if r != 0 {
                log(&format!("TRASH delete failed {} for {}", r, p));
            }
        }
        super::post(super::MSG_REFRESH, 0, 0);
        CoUninitialize();
    });
}

/// Empty the bin with the standard confirmation, progress UI and sound (flags 0), off the UI thread.
pub fn empty() {
    std::thread::spawn(|| unsafe {
        let _ = CoInitializeEx(None, COINIT_APARTMENTTHREADED);
        let _ = SHEmptyRecycleBinW(None, PCWSTR::null(), 0);
        super::post(super::MSG_REFRESH, 0, 0);
        CoUninitialize();
    });
}

/// Premultiplied source-over of `src` onto `dst` (same size), with a vertical colour ramp replacing the source colour.
fn tint_over(dst: &mut Pixels, src: &Pixels, y0: f32, y1: f32, top: [f32; 4], bottom: [f32; 4]) {
    for y in 0..dst.h {
        let t = ((y as f32 - y0) / (y1 - y0)).clamp(0.0, 1.0);
        let mut c = [0.0f32; 4]; // a, r, g, b
        for k in 0..4 {
            c[k] = top[k] + (bottom[k] - top[k]) * t;
        }
        for x in 0..dst.w {
            let o = ((y * dst.w + x) * 4) as usize;
            let a = src.bgra[o + 3] as f32 / 255.0 * c[0] / 255.0;
            if a <= 0.0 {
                continue;
            }
            for (i, v) in [c[3], c[2], c[1], 255.0].iter().enumerate() {
                dst.bgra[o + i] = (v * a + dst.bgra[o + i] as f32 * (1.0 - a)).round().min(255.0) as u8;
            }
        }
    }
}

/// A tapered wire-mesh can with a rim; crumpled paper peeks out when it is full (C# TrashIcon).
pub fn icon(full: bool, size: i32) -> Option<Pixels> {
    let s = size as f32;
    let k = s / 96.0; // the C# pen widths are for its 96+ px icon source
    let (cx, top, bot, tw, bw, rim_h) = (s / 2.0, s * 0.20, s * 0.90, s * 0.31, s * 0.235, s * 0.075);
    let mut g = Gfx::new(size, size)?;
    g.clear(0);
    if full {
        g.fill_poly(&[(cx - tw * 0.8, top + rim_h), (cx - tw * 0.45, top - s * 0.07), (cx - tw * 0.05, top - s * 0.02), (cx + tw * 0.35, top - s * 0.09), (cx + tw * 0.8, top + rim_h)], argb(235, 244, 246, 250));
        g.polyline(&[(cx - tw * 0.45, top - s * 0.07), (cx - tw * 0.05, top - s * 0.02), (cx + tw * 0.35, top - s * 0.09)], 1.5 * k, argb(120, 150, 156, 170));
    }
    let body = [(cx - tw, top), (cx + tw, top), (cx + bw, bot), (cx - bw, bot)];
    let mut shape = Gfx::new(size, size)?;
    shape.clear(0);
    shape.fill_poly(&body, argb(255, 255, 255, 255));
    let mut base = g.to_pixels();
    tint_over(&mut base, &shape.to_pixels(), top, bot, [215.0, 214.0, 220.0, 230.0], [215.0, 150.0, 158.0, 172.0]);
    let base = Img::from_pixels(base)?;
    let mut g = Gfx::new(size, size)?;
    g.clear(0);
    g.blit_exact(&base, 0, 0);
    let mesh = argb(130, 110, 118, 134);
    for i in -2..=2 {
        let f = i as f32 / 3.0;
        g.line(cx + tw * f * 0.95, top + rim_h, cx + bw * f * 0.95, bot - s * 0.03, 1.6 * k, mesh);
    }
    for j in 1..=3 {
        let y = top + rim_h + (bot - top - rim_h) * j as f32 / 4.2;
        let w = tw + (bw - tw) * (y - top) / (bot - top);
        g.line(cx - w * 0.97, y, cx + w * 0.97, y, 1.6 * k, mesh);
    }
    g.polyline(&[body[0], body[1], body[2], body[3], body[0]], 2.2 * k, argb(235, 255, 255, 255));
    let (rx, ry, rw) = (cx - tw - s * 0.03, top - rim_h * 0.5, (tw + s * 0.03) * 2.0);
    g.fill_round(rx, ry, rw, rim_h, rim_h / 2.0, argb(240, 232, 236, 244));
    g.stroke_round(rx, ry, rw, rim_h, rim_h / 2.0, 1.2 * k, argb(200, 120, 128, 144));
    Some(g.to_pixels())
}
