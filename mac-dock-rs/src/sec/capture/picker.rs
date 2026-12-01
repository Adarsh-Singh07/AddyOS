//! Screenshot area picker over a frozen, dimmed copy of the desktop (C# ShotPicker.cs). GDI blits, so it follows the
//! pointer at the monitor's refresh rate.
use super::shot::{self, Pic};
use super::util;
use crate::gfx::*;
use std::cell::RefCell;
use windows::core::BOOL;
use windows::Win32::Foundation::*;
use windows::Win32::Graphics::Dwm::*;
use windows::Win32::Graphics::Gdi::*;
use windows::Win32::UI::Input::KeyboardAndMouse::*;
use windows::Win32::UI::WindowsAndMessaging::*;

#[derive(Clone, Copy, PartialEq)]
enum Drag {
    None,
    New,
    Move,
    Resize,
}
#[derive(Clone)]
enum Chip {
    Free,
    Size(i32, i32, bool), // removable
    Ratio(&'static str, f32),
    Save,
    Last,
    Adjust,
}

struct Layer {
    dc: HDC,
    bmp: HBITMAP,
    old: HGDIOBJ,
    bits: *mut u8,
}
impl Layer {
    fn new(w: i32, h: i32) -> Option<Layer> {
        unsafe {
            let dc = CreateCompatibleDC(None);
            let mut bi = BITMAPINFO::default();
            bi.bmiHeader = BITMAPINFOHEADER { biSize: 40, biWidth: w, biHeight: -h, biPlanes: 1, biBitCount: 32, ..Default::default() };
            let mut bits: *mut std::ffi::c_void = std::ptr::null_mut();
            let bmp = CreateDIBSection(Some(dc), &bi, DIB_RGB_COLORS, &mut bits, None, 0).ok()?;
            let old = SelectObject(dc, bmp.into());
            Some(Layer { dc, bmp, old, bits: bits as *mut u8 })
        }
    }
    fn fill(&self, px: &[u8]) {
        unsafe { std::ptr::copy_nonoverlapping(px.as_ptr(), self.bits, px.len()) }
    }
}
impl Drop for Layer {
    fn drop(&mut self) {
        unsafe {
            SelectObject(self.dc, self.old);
            let _ = DeleteObject(self.bmp.into());
            let _ = DeleteDC(self.dc);
        }
    }
}

struct Picker {
    hwnd: HWND,
    frozen: Pic,
    clear: Layer,
    dim: Layer,
    back: Layer,
    all: RECT,
    windows: bool,
    save: bool,
    rects: Vec<RECT>,
    drag: Drag,
    from: (i32, i32),
    mouse: (i32, i32),
    sel: RECT,
    start: RECT,
    handle: i32,
    held: bool,
    ratio: f32,
    preset: String,
    chips: Vec<(RECT, String, bool, Chip)>,
    main: RECT,
    scale: f32,
    last_click: (u32, i32, i32),
}

thread_local! { static P: RefCell<Option<Picker>> = RefCell::new(None); }
/// "1280x720" or "16:9": applied to the next region picker.
pub static NEXT_PRESET: std::sync::Mutex<Option<String>> = std::sync::Mutex::new(None);

pub fn open() -> bool {
    P.with(|p| p.try_borrow().map(|p| p.is_some()).unwrap_or(true))
}

fn rw(r: &RECT) -> i32 {
    r.right - r.left
}
fn rh(r: &RECT) -> i32 {
    r.bottom - r.top
}
fn empty(r: &RECT) -> bool {
    rw(r) <= 0 || rh(r) <= 0
}
fn has(r: &RECT, p: (i32, i32)) -> bool {
    p.0 >= r.left && p.0 < r.right && p.1 >= r.top && p.1 < r.bottom
}
fn rect(x: i32, y: i32, w: i32, h: i32) -> RECT {
    RECT { left: x, top: y, right: x + w, bottom: y + h }
}
fn between(a: (i32, i32), b: (i32, i32)) -> RECT {
    RECT { left: a.0.min(b.0), top: a.1.min(b.1), right: a.0.max(b.0), bottom: a.1.max(b.1) }
}
fn parse_size(s: &str) -> Option<(i32, i32)> {
    let (a, b) = s.trim().split_once('x')?;
    let (w, h): (i32, i32) = (a.parse().ok()?, b.parse().ok()?);
    (w > 2 && h > 2 && w < 20000 && h < 20000).then_some((w, h))
}
fn saved() -> Vec<String> {
    util::os("capture-presets", "").split(',').filter_map(parse_size).map(|(w, h)| format!("{}x{}", w, h)).collect()
}
fn adjust() -> bool {
    util::on("capture-adjust", false)
}

impl Picker {
    fn px(&self, v: f32) -> i32 {
        (v * self.scale).round() as i32
    }
    fn size(&self) -> (i32, i32) {
        (self.frozen.w, self.frozen.h)
    }
    fn fit(&self, r: RECT) -> RECT {
        let (aw, ah) = self.size();
        let (w, h) = (rw(&r).min(aw), rh(&r).min(ah));
        rect(r.left.clamp(0, aw - w), r.top.clamp(0, ah - h), w, h)
    }
    fn centre(&self) -> (i32, i32) {
        let r = if empty(&self.sel) { self.main } else { self.sel };
        (r.left + rw(&r) / 2, r.top + rh(&r) / 2)
    }
    fn fixed(&mut self, name: &str, w: i32, h: i32) {
        let c = self.centre();
        self.preset = name.into();
        self.ratio = 0.0;
        self.held = true;
        self.sel = self.fit(rect(c.0 - w / 2, c.1 - h / 2, w, h));
    }
    fn set_ratio(&mut self, name: &str, k: f32) {
        let c = self.centre();
        self.preset = name.into();
        self.ratio = k;
        let mut w = if empty(&self.sel) { rw(&self.main) / 2 } else { rw(&self.sel) };
        let mut h = (w as f32 / k).round() as i32;
        if h > rh(&self.main) {
            h = rh(&self.main);
            w = (h as f32 * k).round() as i32;
        }
        self.held = true;
        self.sel = self.fit(rect(c.0 - w / 2, c.1 - h / 2, w, h));
    }
    fn last_local(&self) -> Option<RECT> {
        let r = shot::last_region()?;
        let l = RECT { left: r.left - self.all.left, top: r.top - self.all.top, right: r.right - self.all.left, bottom: r.bottom - self.all.top };
        let (w, h) = self.size();
        let l = shot::intersect(l, rect(0, 0, w, h));
        (!empty(&l)).then_some(l)
    }
    fn use_last(&mut self) {
        if let Some(r) = self.last_local() {
            self.preset = "last".into();
            self.ratio = 0.0;
            self.held = true;
            self.sel = r;
        }
    }
    fn chip(&mut self, c: Chip) {
        match c {
            Chip::Free => {
                self.preset.clear();
                self.ratio = 0.0;
                self.held = false;
                self.sel = RECT::default();
            }
            Chip::Size(w, h, _) => self.fixed(&format!("{}x{}", w, h), w, h),
            Chip::Ratio(n, k) => self.set_ratio(n, k),
            Chip::Save => {
                if rw(&self.sel) >= 3 && rh(&self.sel) >= 3 {
                    let mut l = saved();
                    let s = format!("{}x{}", rw(&self.sel), rh(&self.sel));
                    l.retain(|x| *x != s);
                    l.push(s.clone());
                    while l.len() > 8 {
                        l.remove(0);
                    }
                    util::set("capture-presets", &l.join(","));
                    self.preset = s;
                }
            }
            Chip::Last => self.use_last(),
            Chip::Adjust => util::set_on("capture-adjust", !adjust()),
        }
    }
    fn build_chips(&mut self) {
        let mut v: Vec<(String, bool, Chip)> = vec![("Free".into(), self.preset.is_empty() && !self.held, Chip::Free)];
        let size = |s: &str, removable: bool, preset: &str| parse_size(s).map(|(w, h)| (format!("{} × {}", w, h), preset == s, Chip::Size(w, h, removable)));
        v.extend(size("1280x720", false, &self.preset));
        v.extend(size("1920x1080", false, &self.preset));
        for (n, k) in [("16:9", 16.0 / 9.0), ("4:3", 4.0 / 3.0), ("1:1", 1.0)] {
            v.push((n.into(), self.preset == n, Chip::Ratio(n, k)));
        }
        for s in saved() {
            if s != "1280x720" && s != "1920x1080" {
                v.extend(size(&s, true, &self.preset));
            }
        }
        if self.held && !empty(&self.sel) {
            v.push(("+ Save size".into(), false, Chip::Save));
        }
        if shot::last_region().is_some() {
            v.push(("Last region".into(), self.preset == "last", Chip::Last));
        }
        let a = adjust();
        v.push((if a { "Adjust first: On" } else { "Adjust first: Off" }.into(), a, Chip::Adjust));
        // centred rows near the bottom of the main display
        let (h, gap, max) = (self.px(26.0), self.px(7.0), self.px(760.0).min(rw(&self.main) - 80));
        let mut m = Gfx::new(8, 8);
        let mut rows: Vec<Vec<(i32, String, bool, Chip)>> = vec![vec![]];
        let mut used = 0;
        for (t, lit, c) in v {
            let w = m.as_mut().map(|g| g.measure(&t, 13.0 * self.scale, false) as i32).unwrap_or(80) + self.px(20.0);
            if used > 0 && used + w > max {
                rows.push(vec![]);
                used = 0;
            }
            used += w + gap;
            rows.last_mut().unwrap().push((w, t, lit, c));
        }
        self.chips.clear();
        let mut y = self.main.bottom - self.px(152.0);
        for row in rows {
            let total: i32 = row.iter().map(|r| r.0 + gap).sum::<i32>() - gap;
            let mut x = self.main.left + (rw(&self.main) - total) / 2;
            for (w, t, lit, c) in row {
                self.chips.push((rect(x, y, w, h), t, lit, c));
                x += w + gap;
            }
            y += h + gap;
        }
    }
    fn handles(&self) -> [(i32, i32); 8] {
        let r = self.sel;
        let (mx, my) = (r.left + rw(&r) / 2, r.top + rh(&r) / 2);
        [(r.left, r.top), (mx, r.top), (r.right, r.top), (r.right, my), (r.right, r.bottom), (mx, r.bottom), (r.left, r.bottom), (r.left, my)]
    }
    fn handle_at(&self, p: (i32, i32)) -> i32 {
        if !self.held || empty(&self.sel) {
            return -1;
        }
        let d = self.px(8.0);
        self.handles().iter().position(|h| (p.0 - h.0).abs() <= d && (p.1 - h.1).abs() <= d).map(|i| i as i32).unwrap_or(-1)
    }
    /// A box from the fixed corner toward p, keeping any locked ratio and staying on screen.
    fn corner(&self, a: (i32, i32), p: (i32, i32)) -> RECT {
        let (aw, ah) = self.size();
        let p = (p.0.clamp(0, aw), p.1.clamp(0, ah));
        if self.ratio <= 0.0 {
            return between(a, p);
        }
        let (sx, sy) = (if p.0 < a.0 { -1 } else { 1 }, if p.1 < a.1 { -1 } else { 1 });
        let k = self.ratio;
        let w = ((p.0 - a.0).abs() as f32)
            .max((p.1 - a.1).abs() as f32 * k)
            .min(if sx > 0 { aw - a.0 } else { a.0 } as f32)
            .min(if sy > 0 { ah - a.1 } else { a.1 } as f32 * k);
        between(a, (a.0 + sx * w.round() as i32, a.1 + sy * (w / k).round() as i32))
    }
    fn resized(&self, p: (i32, i32)) -> RECT {
        let s = self.start;
        let (mut l, mut t, mut r, mut b) = (s.left, s.top, s.right, s.bottom);
        let h = self.handle;
        if h % 2 == 0 {
            return self.corner((if h == 0 || h == 6 { r } else { l }, if h == 0 || h == 2 { b } else { t }), p);
        }
        let (aw, ah) = self.size();
        let p = (p.0.clamp(0, aw), p.1.clamp(0, ah));
        match h {
            1 => t = p.1,
            5 => b = p.1,
            3 => r = p.0,
            _ => l = p.0,
        }
        let mut n = between((l, t), (r, b));
        if self.ratio > 0.0 {
            n = if h == 1 || h == 5 {
                let w = (rh(&n) as f32 * self.ratio).round() as i32;
                rect(s.left + (rw(&s) - w) / 2, n.top, w, rh(&n))
            } else {
                let hh = (rw(&n) as f32 / self.ratio).round() as i32;
                rect(n.left, s.top + (rh(&s) - hh) / 2, rw(&n), hh)
            };
            n = self.fit(n);
        }
        n
    }
    fn hover(&mut self, p: (i32, i32)) {
        self.sel = self.rects.iter().find(|r| has(r, p)).copied().unwrap_or_default();
    }
    fn label(&self, r: RECT, w: i32, h: i32) -> (i32, i32) {
        let (aw, ah) = self.size();
        let mut y = r.bottom + 10;
        if y + h > ah - 4 {
            y = r.top - h - 10;
        }
        if y < 4 {
            y = r.top + 10;
        }
        (r.left.min(aw - w - 4).max(4), y)
    }

    unsafe fn pill(&self, x: i32, y: i32, w: i32, h: i32, text: &str, lit: bool, scale: f32) {
        let Some(mut g) = Gfx::new(w, h) else { return };
        g.fill_round(0.0, 0.0, w as f32, h as f32, h as f32 / 2.0, if lit { 0xFF0A84FF } else { argb(225, 20, 20, 22) });
        g.text(text, 0.0, 0.0, w as f32, h as f32, 13.0 * scale, false, 1, true, false, 0xFFFFFFFF);
        blend(self.back.dc, &g.to_pixels(), x, y);
    }

    unsafe fn paint(&self, dc: HDC) {
        let (w, h) = self.size();
        let _ = BitBlt(self.back.dc, 0, 0, w, h, Some(self.dim.dc), 0, 0, SRCCOPY);
        let s = self.sel;
        if !empty(&s) {
            let _ = BitBlt(self.back.dc, s.left, s.top, rw(&s), rh(&s), Some(self.clear.dc), s.left, s.top, SRCCOPY);
            let (color, t, o) = if self.windows { (COLORREF(0x00FF840A), 3, 1) } else { (COLORREF(0x00FFFFFF), 1, 1) };
            let o = RECT { left: s.left - o, top: s.top - o, right: s.right + o, bottom: s.bottom + o };
            let br = CreateSolidBrush(color);
            for r in [rect(o.left, o.top, rw(&o), t), rect(o.left, o.bottom - t, rw(&o), t), rect(o.left, o.top, t, rh(&o)), rect(o.right - t, o.top, t, rh(&o))] {
                FillRect(self.back.dc, &r, br);
            }
            let _ = DeleteObject(br.into());
        }
        if !self.windows {
            if !empty(&s) {
                // the readout follows the monitor the selection is on
                let k = shot::monitor_at(POINT { x: s.left + self.all.left + rw(&s) / 2, y: s.top + self.all.top + rh(&s) / 2 }).2;
                let (lw, lh) = ((104.0 * k) as i32, (24.0 * k) as i32);
                let (x, y) = self.label(s, lw, lh);
                self.pill(x, y, lw, lh, &format!("{} × {}", rw(&s), rh(&s)), false, k);
            } else if self.drag == Drag::None && !self.chips.iter().any(|c| has(&c.0, self.mouse)) {
                let m = self.mouse;
                let k = shot::monitor_at(POINT { x: m.0 + self.all.left, y: m.1 + self.all.top }).2;
                let (lw, lh) = ((96.0 * k) as i32, (24.0 * k) as i32);
                let x = (m.0 + (14.0 * k) as i32).min(w - lw - 4);
                let y = (m.1 + (16.0 * k) as i32).min(h - lh - 4);
                self.pill(x, y, lw, lh, &format!("{}, {}", m.0 + self.all.left, m.1 + self.all.top), false, k);
            }
            if self.held && !empty(&s) && self.drag != Drag::New {
                let d = self.px(8.0);
                let n = d + 4;
                if let Some(mut g) = Gfx::new(n, n) {
                    let c = n as f32 / 2.0;
                    g.fill_circle(c, c, d as f32 / 2.0, 0xFFFFFFFF);
                    g.stroke_circle(c, c, d as f32 / 2.0, 1.4 * self.scale, 0xFF0A84FF);
                    let p = g.to_pixels();
                    for hnd in self.handles() {
                        blend(self.back.dc, &p, hnd.0 - n / 2, hnd.1 - n / 2);
                    }
                }
            }
        }
        // hint and chips step aside while dragging
        if self.drag == Drag::None || self.windows {
            let tip = if self.windows {
                "Click a window  ·  Esc cancels"
            } else if self.held {
                "Return captures  ·  drag to move or resize  ·  arrows nudge  ·  Esc cancels"
            } else if adjust() {
                "Drag to select, then Return  ·  Esc cancels"
            } else {
                "Drag to select, release to capture  ·  Esc cancels"
            };
            let tw = Gfx::new(8, 8).map(|mut g| g.measure(tip, 13.0 * self.scale, false) as i32).unwrap_or(300) + self.px(28.0);
            self.pill(self.main.left + (rw(&self.main) - tw) / 2, self.main.bottom - self.px(188.0), tw, self.px(26.0), tip, false, self.scale);
            if !self.windows {
                for (r, t, lit, _) in &self.chips {
                    self.pill(r.left, r.top, rw(r), rh(r), t, *lit, self.scale);
                }
            }
        }
        let _ = BitBlt(dc, 0, 0, w, h, Some(self.back.dc), 0, 0, SRCCOPY);
    }

    fn cursor_shape(&self) -> windows::core::PCWSTR {
        if self.windows {
            return IDC_HAND;
        }
        if self.chips.iter().any(|c| has(&c.0, self.mouse)) {
            return IDC_HAND;
        }
        let h = if self.drag == Drag::Resize { self.handle } else { self.handle_at(self.mouse) };
        match h {
            0 | 4 => IDC_SIZENWSE,
            2 | 6 => IDC_SIZENESW,
            1 | 5 => IDC_SIZENS,
            3 | 7 => IDC_SIZEWE,
            _ if self.drag == Drag::Move || (self.drag == Drag::None && self.held && has(&self.sel, self.mouse)) => IDC_SIZEALL,
            _ => IDC_CROSS,
        }
    }
}

unsafe fn blend(dc: HDC, p: &Pixels, x: i32, y: i32) {
    let Some(l) = Layer::new(p.w, p.h) else { return };
    l.fill(&p.bgra);
    let f = BLENDFUNCTION { BlendOp: 0, BlendFlags: 0, SourceConstantAlpha: 255, AlphaFormat: 1 };
    let _ = AlphaBlend(dc, x, y, p.w, p.h, l.dc, 0, 0, p.w, p.h, f);
}

unsafe extern "system" fn each(h: HWND, lp: LPARAM) -> BOOL {
    let v = &mut *(lp.0 as *mut (u32, RECT, Vec<RECT>));
    let mut pid = 0u32;
    GetWindowThreadProcessId(h, Some(&mut pid));
    if pid == v.0 || !IsWindowVisible(h).as_bool() || IsIconic(h).as_bool() {
        return true.into();
    }
    let mut cloaked = 0u32;
    if DwmGetWindowAttribute(h, DWMWA_CLOAKED, &mut cloaked as *mut _ as *mut _, 4).is_ok() && cloaked != 0 {
        return true.into();
    }
    if GetWindowLongW(h, GWL_EXSTYLE) & 0x20 != 0 {
        return true.into(); // click-through overlays
    }
    let mut cls = [0u16; 64];
    let n = GetClassNameW(h, &mut cls).max(0) as usize;
    let cls = String::from_utf16_lossy(&cls[..n]);
    if cls == "Progman" || cls == "WorkerW" {
        return true.into();
    }
    let mut r = RECT::default();
    if DwmGetWindowAttribute(h, DWMWA_EXTENDED_FRAME_BOUNDS, &mut r as *mut _ as *mut _, 16).is_err() && GetWindowRect(h, &mut r).is_err() {
        return true.into();
    }
    if rw(&r) < 60 || rh(&r) < 40 {
        return true.into();
    }
    let s = v.1;
    let l = RECT { left: r.left - s.left, top: r.top - s.top, right: r.right - s.left, bottom: r.bottom - s.top };
    let l = shot::intersect(l, rect(0, 0, rw(&s), rh(&s)));
    if !empty(&l) {
        v.2.push(l); // top-most first
    }
    true.into()
}

pub fn show(frozen: Pic, all: RECT, windows: bool, save: bool) {
    let (w, h) = (frozen.w, frozen.h);
    let (Some(clear), Some(dim), Some(back)) = (Layer::new(w, h), Layer::new(w, h), Layer::new(w, h)) else { return };
    clear.fill(&frozen.px);
    let shade: Vec<u8> = frozen.px.iter().map(|&v| ((v as u32 * 150) / 255) as u8).collect();
    dim.fill(&shade);
    let mut rects = Vec::new();
    if windows {
        let mut v = (std::process::id(), all, Vec::new());
        unsafe {
            let _ = EnumWindows(Some(each), LPARAM(&mut v as *mut _ as isize));
        }
        rects = v.2;
    }
    let (pm, _, scale) = shot::primary();
    let main = RECT { left: pm.left - all.left, top: pm.top - all.top, right: pm.right - all.left, bottom: pm.bottom - all.top };
    let hwnd = crate::win::create(super::ID_PICKER, false, true, false, false, all.left, all.top, w, h);
    let c = shot::cursor();
    let mut p = Picker { hwnd, frozen, clear, dim, back, all, windows, save, rects, drag: Drag::None, from: (0, 0), mouse: (c.x - all.left, c.y - all.top), sel: RECT::default(), start: RECT::default(), handle: -1, held: false, ratio: 0.0, preset: String::new(), chips: vec![], main, scale, last_click: (0, 0, 0) };
    let wanted = NEXT_PRESET.lock().unwrap().take();
    if windows {
        p.hover(p.mouse);
    } else {
        p.build_chips();
        match wanted.as_deref() {
            Some(s) if parse_size(s).is_some() => {
                let (a, b) = parse_size(s).unwrap();
                p.fixed(s, a, b);
            }
            Some(s) if s.contains(':') => {
                let (a, b) = s.split_once(':').unwrap();
                let (a, b): (f32, f32) = (a.parse().unwrap_or(1.0), b.parse().unwrap_or(1.0));
                p.set_ratio(s, a / b.max(0.01));
            }
            _ if adjust() => p.use_last(),
            _ => {}
        }
        p.build_chips();
    }
    P.with(|s| *s.borrow_mut() = Some(p));
    unsafe {
        let off = BOOL(1);
        let _ = DwmSetWindowAttribute(hwnd, DWMWA_TRANSITIONS_FORCEDISABLED, &off as *const _ as *const _, 4);
        let _ = ShowWindow(hwnd, SW_SHOW);
        let _ = SetForegroundWindow(hwnd);
        let _ = SetFocus(Some(hwnd));
        let _ = UpdateWindow(hwnd);
    }
}

/// Closes the picker; `take` captures the current box.
fn close(take: bool) {
    let Some(p) = P.with(|s| s.borrow_mut().take()) else { return };
    unsafe {
        let _ = ReleaseCapture();
        let _ = DestroyWindow(p.hwnd);
    }
    if take {
        shot::picked(&p.frozen, p.all, p.sel, p.windows, p.save);
    }
}

enum Next {
    Stay,
    Close(bool),
}

pub unsafe fn proc(h: HWND, m: u32, wp: WPARAM, lp: LPARAM) -> LRESULT {
    match m {
        WM_ERASEBKGND => return LRESULT(1),
        WM_PAINT => {
            let mut ps = PAINTSTRUCT::default();
            let dc = BeginPaint(h, &mut ps);
            P.with(|s| {
                if let Ok(s) = s.try_borrow() {
                    if let Some(p) = s.as_ref() {
                        p.paint(dc);
                    }
                }
            });
            let _ = EndPaint(h, &ps);
            return LRESULT(0);
        }
        WM_SETCURSOR => {
            let c = P.with(|s| s.try_borrow().ok().and_then(|s| s.as_ref().map(|p| p.cursor_shape())));
            if let Some(c) = c {
                SetCursor(LoadCursorW(None, c).ok());
                return LRESULT(1);
            }
        }
        WM_LBUTTONDOWN | WM_RBUTTONDOWN | WM_MOUSEMOVE | WM_LBUTTONUP | WM_KEYDOWN | WM_KEYUP | WM_SYSKEYDOWN => {}
        _ => return DefWindowProcW(h, m, wp, lp),
    }
    let next = P.with(|s| {
        let Ok(mut s) = s.try_borrow_mut() else { return Next::Stay };
        let Some(p) = s.as_mut() else { return Next::Stay };
        let pt = crate::win::lparam_xy(lp);
        match m {
            WM_LBUTTONDOWN | WM_RBUTTONDOWN => {
                let left = m == WM_LBUTTONDOWN;
                if !p.windows {
                    if let Some((_, _, _, c)) = p.chips.iter().find(|c| has(&c.0, pt)).cloned() {
                        if left {
                            p.chip(c);
                        } else if let Chip::Size(w, h, true) = c {
                            let mut l = saved();
                            l.retain(|x| *x != format!("{}x{}", w, h));
                            util::set("capture-presets", &l.join(","));
                        }
                        p.build_chips();
                        return Next::Stay;
                    }
                }
                if !left {
                    return Next::Close(false);
                }
                SetCapture(h);
                p.from = pt;
                p.start = p.sel;
                if p.windows {
                    p.drag = Drag::New;
                    return Next::Stay;
                }
                let now = windows::Win32::System::SystemInformation::GetTickCount();
                let double = now.wrapping_sub(p.last_click.0) <= GetDoubleClickTime() && (pt.0 - p.last_click.1).abs() <= 4 && (pt.1 - p.last_click.2).abs() <= 4;
                p.last_click = (now, pt.0, pt.1);
                if double && p.held && has(&p.sel, pt) && rw(&p.sel) > 2 && rh(&p.sel) > 2 {
                    return Next::Close(true);
                }
                p.handle = p.handle_at(pt);
                if p.handle >= 0 {
                    p.drag = Drag::Resize;
                    if p.ratio <= 0.0 {
                        p.preset.clear();
                    }
                } else if p.held && has(&p.sel, pt) {
                    p.drag = Drag::Move;
                } else {
                    p.drag = Drag::New;
                    p.held = false;
                    if p.ratio <= 0.0 {
                        p.preset.clear();
                    }
                    p.sel = RECT::default();
                }
            }
            WM_MOUSEMOVE => {
                let last = p.mouse;
                p.mouse = pt;
                if p.windows {
                    p.hover(pt);
                } else {
                    match p.drag {
                        Drag::New => {
                            if GetKeyState(VK_SPACE.0 as i32) < 0 {
                                // Space moves the box while drawing it
                                p.from = (p.from.0 + pt.0 - last.0, p.from.1 + pt.1 - last.1);
                            }
                            if pt != p.from {
                                p.sel = p.corner(p.from, pt);
                            }
                        }
                        Drag::Move => {
                            let (dx, dy) = (pt.0 - p.from.0, pt.1 - p.from.1);
                            p.sel = p.fit(rect(p.start.left + dx, p.start.top + dy, rw(&p.start), rh(&p.start)));
                        }
                        Drag::Resize => p.sel = p.resized(pt),
                        Drag::None => {}
                    }
                }
            }
            WM_LBUTTONUP => {
                if p.drag == Drag::None {
                    return Next::Stay;
                }
                let was = p.drag;
                p.drag = Drag::None;
                if p.windows {
                    p.hover(pt);
                    return if rw(&p.sel) > 2 { Next::Close(true) } else { Next::Stay };
                }
                if was == Drag::New {
                    if rw(&p.sel) <= 2 || rh(&p.sel) <= 2 {
                        p.sel = RECT::default();
                    } else if !adjust() {
                        return Next::Close(true);
                    } else {
                        p.held = true;
                    }
                }
                p.build_chips();
                let _ = ReleaseCapture();
            }
            WM_KEYDOWN | WM_SYSKEYDOWN => {
                let k = VIRTUAL_KEY(wp.0 as u16);
                if k == VK_ESCAPE {
                    return Next::Close(false);
                }
                if p.windows {
                    return Next::Stay;
                }
                if k == VK_RETURN {
                    return if rw(&p.sel) > 2 && rh(&p.sel) > 2 { Next::Close(true) } else { Next::Stay };
                }
                if !empty(&p.sel) && [VK_LEFT, VK_RIGHT, VK_UP, VK_DOWN].contains(&k) {
                    let step = if GetKeyState(VK_CONTROL.0 as i32) < 0 { 10 } else { 1 };
                    let dx = if k == VK_LEFT { -step } else if k == VK_RIGHT { step } else { 0 };
                    let dy = if k == VK_UP { -step } else if k == VK_DOWN { step } else { 0 };
                    p.held = true;
                    let mut r = p.sel;
                    if GetKeyState(VK_SHIFT.0 as i32) < 0 {
                        let (mut w, mut hh) = ((rw(&r) + dx).max(3), (rh(&r) + dy).max(3));
                        if p.ratio > 0.0 {
                            if dx != 0 {
                                hh = ((w as f32 / p.ratio).round() as i32).max(3);
                            } else {
                                w = ((hh as f32 * p.ratio).round() as i32).max(3);
                            }
                        } else {
                            p.preset.clear();
                        }
                        r = rect(r.left, r.top, w, hh);
                    } else {
                        r = rect(r.left + dx, r.top + dy, rw(&r), rh(&r));
                    }
                    p.sel = p.fit(r);
                    p.build_chips();
                }
            }
            _ => {}
        }
        Next::Stay
    });
    match next {
        Next::Close(take) => close(take),
        Next::Stay => {
            let _ = InvalidateRect(Some(h), None, false);
        }
    }
    LRESULT(0)
}
