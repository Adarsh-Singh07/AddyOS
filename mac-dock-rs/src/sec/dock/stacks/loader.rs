//! Background loading of a folder stack (C# DownloadsFan.Prefetch): the newest 10 items with their icons, then
//! picture / video thumbnails. Results are cached per folder and re-read only when the folder changes.
use crate::gfx::{Gfx, Img, Pixels};
use crate::util::{pw, wide};
use std::collections::{HashMap, HashSet};
use std::io::{Read, Seek, SeekFrom};
use std::os::windows::fs::MetadataExt;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex};
use std::time::SystemTime;
use windows::Win32::Foundation::SIZE;
use windows::Win32::Graphics::Gdi::*;
use windows::Win32::System::Com::{CoInitializeEx, COINIT_APARTMENTTHREADED};
use windows::Win32::System::Threading::{GetCurrentThread, SetThreadPriority, THREAD_PRIORITY_BELOW_NORMAL};
use windows::Win32::UI::Shell::*;
use windows::Win32::UI::WindowsAndMessaging::DestroyIcon;

pub const MAX_ITEMS: usize = 10;
const THUMB: i32 = 60;
const ICON_PX: i32 = 128;

/// Plain pixel data that may cross threads.
#[derive(Clone)]
pub struct Raw {
    pub w: i32,
    pub h: i32,
    pub bgra: Vec<u8>,
}
impl Raw {
    fn of(p: Pixels) -> Raw {
        Raw { w: p.w, h: p.h, bgra: p.bgra }
    }
    pub fn img(&self) -> Option<Img> {
        Img::from_pixels(Pixels { w: self.w, h: self.h, bgra: self.bgra.clone() })
    }
}

pub struct Entry {
    pub path: String,
    pub name: String,
    pub dir: bool,
    pub icon: Option<Raw>,
    pub thumb: Mutex<Option<Raw>>,
}

pub struct Loaded {
    pub stamp: Option<SystemTime>,
    pub items: Vec<Entry>,
    pub thumbs_done: AtomicBool,
}

static CACHE: Mutex<Option<HashMap<String, Arc<Loaded>>>> = Mutex::new(None);
static INFLIGHT: Mutex<Option<HashSet<String>>> = Mutex::new(None);

fn stamp_of(folder: &str) -> Option<SystemTime> {
    std::fs::metadata(folder).and_then(|m| m.modified()).ok()
}

pub fn cached(folder: &str) -> Option<Arc<Loaded>> {
    let stamp = stamp_of(folder);
    let c = CACHE.lock().ok()?;
    c.as_ref()?.get(&folder.to_lowercase()).filter(|l| l.stamp == stamp).cloned()
}

pub fn prefetch(folder: &str) {
    if cached(folder).is_some() {
        return;
    }
    let key = folder.to_lowercase();
    match INFLIGHT.lock() {
        Ok(mut f) => {
            if !f.get_or_insert_with(HashSet::new).insert(key.clone()) {
                return;
            }
        }
        Err(_) => return,
    }
    let folder = folder.to_string();
    std::thread::spawn(move || {
        unsafe {
            // shell thumbnail providers (video frames) need an STA thread
            let _ = CoInitializeEx(None, COINIT_APARTMENTTHREADED);
            let _ = SetThreadPriority(GetCurrentThread(), THREAD_PRIORITY_BELOW_NORMAL);
        }
        let r = std::panic::catch_unwind(|| load(&folder, &key));
        if r.is_err() {
            crate::util::log(&format!("stack load failed: {}", folder));
        }
        if let Ok(mut f) = INFLIGHT.lock() {
            if let Some(s) = f.as_mut() {
                s.remove(&key);
            }
        }
    });
}

fn load(folder: &str, key: &str) {
    let stamp = stamp_of(folder);
    let mut found: Vec<(u64, String, String, bool)> = vec![];
    if let Ok(rd) = std::fs::read_dir(folder) {
        for e in rd.flatten() {
            let Ok(md) = e.metadata() else { continue };
            if md.file_attributes() & (0x2 | 0x4) != 0 {
                continue; // hidden or system
            }
            let name = e.file_name().to_string_lossy().to_string();
            if matches!(ext(&name).as_str(), "crdownload" | "tmp" | "part" | "partial") {
                continue;
            }
            let t = md.creation_time().max(md.last_write_time());
            found.push((t, name, e.path().to_string_lossy().to_string(), md.is_dir()));
        }
    }
    found.sort_by(|a, b| b.0.cmp(&a.0));
    found.truncate(MAX_ITEMS);
    let items = found.into_iter().map(|(_, name, path, dir)| Entry { icon: Some(icon_for(&path, &name, dir)).flatten(), path, name, dir, thumb: Mutex::new(None) }).collect();
    let ld = Arc::new(Loaded { stamp, items, thumbs_done: AtomicBool::new(false) });
    if let Ok(mut c) = CACHE.lock() {
        c.get_or_insert_with(HashMap::new).insert(key.to_string(), ld.clone());
    }
    for it in ld.items.iter().filter(|i| !i.dir && is_picture(&i.path)) {
        if let Some(t) = make_thumb(&it.path) {
            if let Ok(mut slot) = it.thumb.lock() {
                *slot = Some(t);
            }
        }
    }
    ld.thumbs_done.store(true, Ordering::SeqCst);
}

fn ext(p: &str) -> String {
    std::path::Path::new(p).extension().map(|e| e.to_string_lossy().to_lowercase()).unwrap_or_default()
}
fn is_video(p: &str) -> bool {
    matches!(ext(p).as_str(), "mp4" | "mov" | "mkv" | "avi" | "webm" | "wmv" | "m4v")
}
fn is_picture(p: &str) -> bool {
    is_video(p) || matches!(ext(p).as_str(), "png" | "jpg" | "jpeg" | "bmp" | "gif")
}

fn blank(p: &Pixels) -> bool {
    !p.bgra.chunks_exact(4).any(|c| c[3] > 8)
}

/// Never blank: the shell's image, then the icon of the file type, then a lettered tile.
fn icon_for(path: &str, name: &str, dir: bool) -> Option<Raw> {
    // .url files: the shell's handler runs the browser (Controlled Folder Access popups), so ask by type only
    if ext(path) != "url" {
        unsafe {
            let w = wide(path);
            if let Ok(f) = SHCreateItemFromParsingName::<_, _, IShellItemImageFactory>(pw(&w), None) {
                if let Ok(hbm) = f.GetImage(SIZE { cx: ICON_PX, cy: ICON_PX }, SIIGBF_ICONONLY | SIIGBF_BIGGERSIZEOK) {
                    let p = Pixels::from_hbitmap(hbm);
                    let _ = DeleteObject(hbm.into());
                    if let Some(p) = p.filter(|p| !blank(p)) {
                        return Some(Raw::of(p.fit(ICON_PX)));
                    }
                }
            }
        }
    }
    crate::util::log(&format!("stack icon fallback: {}", path));
    let by_type = {
        let e = ext(path);
        if dir { "folder".to_string() } else if e.is_empty() { "file".to_string() } else { format!(".{}", e) }
    };
    unsafe {
        use windows::Win32::Storage::FileSystem::{FILE_ATTRIBUTE_DIRECTORY, FILE_ATTRIBUTE_NORMAL};
        let w = wide(&by_type);
        let mut info = SHFILEINFOW::default();
        let attr = if dir { FILE_ATTRIBUTE_DIRECTORY } else { FILE_ATTRIBUTE_NORMAL };
        if SHGetFileInfoW(pw(&w), attr, Some(&mut info), std::mem::size_of::<SHFILEINFOW>() as u32, SHGFI_ICON | SHGFI_LARGEICON | SHGFI_USEFILEATTRIBUTES) != 0 && !info.hIcon.is_invalid() {
            let p = crate::icons::from_hicon(info.hIcon);
            let _ = DestroyIcon(info.hIcon);
            if let Some(p) = p.filter(|p| !blank(p)) {
                return Some(Raw::of(p));
            }
        }
    }
    generic(name, 96)
}

/// Rounded gradient tile with the item's initial (C# ShellIcons.Generic).
fn generic(name: &str, size: i32) -> Option<Raw> {
    let mut g = Gfx::new(size, size)?;
    g.clear(0);
    let s = size as f32;
    let (m, d) = (s * 0.06, s - s * 0.12);
    g.fill_round_grad(m, m, d, d, d * 0.22, 0xFF96A0B4, 0xFF5A647D);
    let ini: String = name.trim().chars().next().map(|c| c.to_uppercase().collect()).unwrap_or_else(|| "?".into());
    g.text(&ini, 0.0, 0.0, s, s, s * 0.46, true, 1, true, false, 0xFFFFFFFF);
    Some(Raw::of(g.to_pixels()))
}

/// High-quality resize through the canvas.
fn resize(src: &Raw, w: i32, h: i32) -> Option<Raw> {
    let img = src.img()?;
    let mut g = Gfx::new(w, h)?;
    g.clear(0);
    g.set_fast(false);
    g.image(&img, 0.0, 0.0, w as f32, h as f32, 1.0);
    Some(Raw::of(g.to_pixels()))
}

fn crop(src: &Raw, x: i32, y: i32, w: i32, h: i32) -> Raw {
    let mut out = vec![0u8; (w * h * 4) as usize];
    for row in 0..h {
        let s = (((y + row) * src.w + x) * 4) as usize;
        let d = (row * w * 4) as usize;
        out[d..d + (w * 4) as usize].copy_from_slice(&src.bgra[s..s + (w * 4) as usize]);
    }
    Raw { w, h, bgra: out }
}

/// The shell's thumbnail as stored (premultiplied), decoded outside GDI+.
fn shell_thumb(path: &str) -> Option<Raw> {
    unsafe {
        let w = wide(path);
        let f = SHCreateItemFromParsingName::<_, _, IShellItemImageFactory>(pw(&w), None).ok()?;
        let hbm = f.GetImage(SIZE { cx: THUMB, cy: THUMB }, SIIGBF_BIGGERSIZEOK).ok()?;
        let mut bm = BITMAP::default();
        let ok = GetObjectW(hbm.into(), std::mem::size_of::<BITMAP>() as i32, Some(&mut bm as *mut _ as *mut _)) != 0;
        let (bw, bh) = (bm.bmWidth, bm.bmHeight.abs());
        let mut out = None;
        if ok && bw > 0 && bh > 0 && bw <= 4096 && bh <= 4096 {
            let mut bi = BITMAPINFO::default();
            bi.bmiHeader.biSize = std::mem::size_of::<BITMAPINFOHEADER>() as u32;
            bi.bmiHeader.biWidth = bw;
            bi.bmiHeader.biHeight = -bh;
            bi.bmiHeader.biPlanes = 1;
            bi.bmiHeader.biBitCount = 32;
            let mut buf = vec![0u8; (bw * bh * 4) as usize];
            let dc = GetDC(None);
            let n = GetDIBits(dc, hbm, 0, bh as u32, Some(buf.as_mut_ptr() as *mut _), &mut bi, DIB_RGB_COLORS);
            ReleaseDC(None, dc);
            if n != 0 && buf.chunks_exact(4).any(|c| c[3] > 8) {
                out = Some(Raw { w: bw, h: bh, bgra: buf });
            }
        }
        let _ = DeleteObject(hbm.into());
        out.and_then(|r| resize(&r, THUMB, THUMB))
    }
}

/// Trim the transparent padding Windows adds to square thumbnails; None when there is nothing to trim.
fn trim_padding(t: &Raw) -> Option<Raw> {
    let (mut x0, mut y0, mut x1, mut y1) = (t.w, t.h, -1, -1);
    for y in 0..t.h {
        for x in 0..t.w {
            if t.bgra[((y * t.w + x) * 4 + 3) as usize] > 12 {
                x0 = x0.min(x);
                x1 = x1.max(x);
                y0 = y0.min(y);
                y1 = y1.max(y);
            }
        }
    }
    if x1 < 0 || (x0 == 0 && y0 == 0 && x1 == t.w - 1 && y1 == t.h - 1) {
        return None;
    }
    Some(crop(t, x0, y0, x1 - x0 + 1, y1 - y0 + 1))
}

/// The part of the thumbnail that holds the picture when its real aspect is known; None if it already fits.
fn crop_to_aspect(t: &Raw, real: (i64, i64)) -> Option<Raw> {
    let sc = (t.w as f64 / real.0 as f64).min(t.h as f64 / real.1 as f64);
    let cw = ((real.0 as f64 * sc).round() as i32).clamp(1, t.w);
    let ch = ((real.1 as f64 * sc).round() as i32).clamp(1, t.h);
    if (cw - t.w).abs() <= 1 && (ch - t.h).abs() <= 1 {
        return None;
    }
    Some(crop(t, (t.w - cw) / 2, (t.h - ch) / 2, cw, ch))
}

fn fit_icon(t: &Raw) -> Option<Raw> {
    let sc = (THUMB as f64 / t.w as f64).min(THUMB as f64 / t.h as f64);
    resize(t, ((t.w as f64 * sc) as i32).max(1), ((t.h as f64 * sc) as i32).max(1))
}

/// Soft rounded corners (radius max(3, 10 % of the long side)), applied to the pixels once.
fn round_corners(mut t: Raw) -> Raw {
    let r = (0.1 * t.w.max(t.h) as f32).max(3.0).min(t.w.min(t.h) as f32 / 2.0);
    for y in 0..t.h {
        for x in 0..t.w {
            let (px, py) = (x as f32 + 0.5, y as f32 + 0.5);
            let dx = (r - px).max(px - (t.w as f32 - r)).max(0.0);
            let dy = (r - py).max(py - (t.h as f32 - r)).max(0.0);
            if dx > 0.0 && dy > 0.0 {
                let cov = (r - (dx * dx + dy * dy).sqrt() + 0.5).clamp(0.0, 1.0);
                let o = ((y * t.w + x) * 4) as usize;
                for c in 0..4 {
                    t.bgra[o + c] = (t.bgra[o + c] as f32 * cov).round() as u8;
                }
            }
        }
    }
    t
}

fn make_thumb(path: &str) -> Option<Raw> {
    if let Some(t0) = shell_thumb(path) {
        // true shape from the file header; unknown formats: trim transparent padding
        let t = match probe(path) {
            Some(real) => crop_to_aspect(&t0, real).or_else(|| trim_padding(&t0)),
            None => trim_padding(&t0),
        }
        .unwrap_or(t0);
        return fit_icon(&t).map(round_corners);
    }
    if is_video(path) || std::fs::metadata(path).ok()?.len() > 3 * 1024 * 1024 {
        return None;
    }
    let p = Pixels::from_file(path)?;
    fit_icon(&Raw::of(p)).map(round_corners)
}

// ---------- real pixel size from the file header (C# MediaSize) ----------

fn be32(b: &[u8], o: usize) -> u32 {
    u32::from_be_bytes([b[o], b[o + 1], b[o + 2], b[o + 3]])
}

pub fn probe(path: &str) -> Option<(i64, i64)> {
    let e = ext(path);
    let mut f = std::fs::File::open(path).ok()?;
    let s = match e.as_str() {
        "png" => {
            let mut b = [0u8; 24];
            f.read_exact(&mut b).ok()?;
            if b[1] != 0x50 {
                return None;
            }
            (be32(&b, 16) as i64, be32(&b, 20) as i64)
        }
        "gif" => {
            let mut b = [0u8; 10];
            f.read_exact(&mut b).ok()?;
            ((b[6] as i64) | (b[7] as i64) << 8, (b[8] as i64) | (b[9] as i64) << 8)
        }
        "bmp" => {
            let mut b = [0u8; 26];
            f.read_exact(&mut b).ok()?;
            let le = |o: usize| i32::from_le_bytes([b[o], b[o + 1], b[o + 2], b[o + 3]]) as i64;
            (le(18), le(22).abs())
        }
        "jpg" | "jpeg" => jpeg(&mut std::io::BufReader::new(f))?,
        "mp4" | "mov" | "m4v" => {
            let len = f.metadata().ok()?.len();
            boxes(&mut f, 0, len, 0)?
        }
        _ => return None,
    };
    (s.0 > 0 && s.1 > 0).then_some(s)
}

fn jpeg(r: &mut impl Read) -> Option<(i64, i64)> {
    let mut bytes = r.bytes();
    let mut next = move || bytes.next().and_then(|b| b.ok());
    if next()? != 0xFF || next()? != 0xD8 {
        return None;
    }
    for _ in 0..400 {
        while next()? != 0xFF {}
        let mut c = next()?;
        while c == 0xFF {
            c = next()?;
        }
        if c == 0xD8 || c == 0x01 || (0xD0..=0xD7).contains(&c) {
            continue;
        }
        let (hi, lo) = (next()?, next()?);
        let len = (hi as usize) << 8 | lo as usize;
        if (0xC0..=0xCF).contains(&c) && c != 0xC4 && c != 0xC8 && c != 0xCC {
            let b = [next()?, next()?, next()?, next()?, next()?];
            return Some(((b[3] as i64) << 8 | b[4] as i64, (b[1] as i64) << 8 | b[2] as i64));
        }
        for _ in 0..len.saturating_sub(2) {
            next()?;
        }
    }
    None
}

/// MP4/MOV: moov > trak > tkhd carries the display size (16.16) and a rotation matrix.
fn boxes(f: &mut std::fs::File, start: u64, end: u64, depth: u32) -> Option<(i64, i64)> {
    let mut pos = start;
    let mut guard = 0;
    while pos + 8 <= end && guard < 4000 {
        guard += 1;
        f.seek(SeekFrom::Start(pos)).ok()?;
        let mut h = [0u8; 16];
        let got = f.read(&mut h).ok()?;
        if got < 8 {
            return None;
        }
        let mut size = be32(&h, 0) as u64;
        let mut hdr = 8u64;
        if size == 1 && got >= 16 {
            size = (be32(&h, 8) as u64) << 32 | be32(&h, 12) as u64;
            hdr = 16;
        } else if size == 0 {
            size = end - pos;
        }
        if size < hdr {
            return None;
        }
        let kind = &h[4..8];
        if kind == b"moov" || kind == b"trak" {
            if depth < 3 {
                if let Some(r) = boxes(f, pos + hdr, end.min(pos.saturating_add(size)), depth + 1) {
                    return Some(r);
                }
            }
        } else if kind == b"tkhd" {
            f.seek(SeekFrom::Start(pos + hdr)).ok()?;
            let mut b = [0u8; 92];
            let n = f.read(&mut b).ok()?;
            if n < 84 {
                return None;
            }
            let o = if b[0] == 1 { 4 + 8 + 8 + 4 + 4 + 8 + 8 + 2 + 2 + 2 + 2 } else { 4 + 4 + 4 + 4 + 4 + 4 + 8 + 2 + 2 + 2 + 2 };
            if o + 44 > n {
                return None;
            }
            let (a, bb) = (be32(&b, o), be32(&b, o + 4));
            let (w, hh) = (be32(&b, o + 36) as f64 / 65536.0, be32(&b, o + 40) as f64 / 65536.0);
            if w > 0.0 && hh > 0.0 {
                let (w, hh) = (w.round() as i64, hh.round() as i64);
                return Some(if a == 0 && bb != 0 { (hh, w) } else { (w, hh) });
            }
        }
        pos = pos.checked_add(size)?;
    }
    None
}
