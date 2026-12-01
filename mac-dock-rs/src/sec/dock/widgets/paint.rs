//! Tile canvas: the iOS-style squircle plate, vector glyph helpers and text (128 px tiles, as the C# build).
use crate::gfx::{Gfx, Img, Pixels};

pub const S: i32 = 128;

type Pt = (f32, f32);

pub fn bezier(p: [Pt; 4], out: &mut Vec<Pt>) {
    for i in 0..=24 {
        let t = i as f32 / 24.0;
        let u = 1.0 - t;
        let (a, b, c, d) = (u * u * u, 3.0 * u * u * t, 3.0 * u * t * t, t * t * t);
        out.push((a * p[0].0 + b * p[1].0 + c * p[2].0 + d * p[3].0, a * p[0].1 + b * p[1].1 + c * p[2].1 + d * p[3].1));
    }
}
/// Points along a circle arc, angles in degrees, clockwise from the x axis (GDI+ AddArc).
pub fn arc_pts(cx: f32, cy: f32, rx: f32, ry: f32, start: f32, sweep: f32, out: &mut Vec<Pt>) {
    for i in 0..=32 {
        let a = (start + sweep * i as f32 / 32.0).to_radians();
        out.push((cx + rx * a.cos(), cy + ry * a.sin()));
    }
}
/// Continuous-corner squircle (C# IslandForm.Continuous).
pub fn squircle(x: f32, y: f32, w: f32, h: f32, radius: f32) -> Vec<Pt> {
    let half = (w.min(h) / 2.0).max(0.5);
    let radius = radius.min(half).max(0.5);
    let e = (radius * 1.28).min(half);
    let t = ((e / radius - 1.0) / 0.28).clamp(0.0, 1.0);
    let k = e * (0.4477 * (1.0 - t) + 0.30 * t);
    let (l, tp, r, b) = (x, y, x + w, y + h);
    let mut p = vec![];
    bezier([(l, tp + e), (l, tp + k), (l + k, tp), (l + e, tp)], &mut p);
    bezier([(r - e, tp), (r - k, tp), (r, tp + k), (r, tp + e)], &mut p);
    bezier([(r, b - e), (r, b - k), (r - k, b), (r - e, b)], &mut p);
    bezier([(l + e, b), (l + k, b), (l, b - k), (l, b - e)], &mut p);
    p
}

thread_local! { static FACE: std::cell::OnceCell<Vec<u8>> = const { std::cell::OnceCell::new() }; }

/// Coverage (0..255) of a polygon on a canvas.
pub fn mask(w: i32, h: i32, pts: &[Pt]) -> Vec<u8> {
    match Gfx::new(w, h) {
        Some(mut g) => {
            g.clear(0);
            g.fill_poly(pts, 0xFFFF_FFFF);
            g.to_pixels().bgra.chunks_exact(4).map(|p| p[3]).collect()
        }
        None => vec![0; (w * h) as usize],
    }
}
fn face_mask() -> Vec<u8> {
    FACE.with(|f| f.get_or_init(|| mask(S, S, &squircle(2.0, 2.0, (S - 4) as f32, (S - 4) as f32, S as f32 * 0.225))).clone())
}

fn mix(a: u32, b: u32, t: f32, shift: u32) -> f32 {
    let (a, b) = (((a >> shift) & 255) as f32, ((b >> shift) & 255) as f32);
    a + (b - a) * t
}

pub struct Tile {
    pub g: Gfx,
    pub s: f32,
}

impl Tile {
    pub fn new() -> Option<Tile> {
        let mut g = Gfx::new(S, S)?;
        g.clear(0);
        Some(Tile { g, s: S as f32 })
    }
    pub fn finish(self) -> Option<Img> {
        Img::from_pixels(self.g.to_pixels())
    }
    /// Vertical gradient (over rows y0..y1) painted inside the face, limited to those rows.
    fn paint_face(&mut self, y0: f32, y1: f32, top: u32, bottom: u32) {
        let m = face_mask();
        let mut px = vec![0u8; (S * S * 4) as usize];
        for y in 0..S {
            let yc = y as f32 + 0.5;
            let cover = (y1 - y as f32).min(y as f32 + 1.0 - y0).clamp(0.0, 1.0);
            if cover <= 0.0 {
                continue;
            }
            let t = ((yc - y0) / (y1 - y0).max(1.0)).clamp(0.0, 1.0);
            let c = [mix(top, bottom, t, 0), mix(top, bottom, t, 8), mix(top, bottom, t, 16)];
            let a = mix(top, bottom, t, 24) * cover / 255.0;
            for x in 0..S {
                let i = (y * S + x) as usize;
                let al = a * m[i] as f32 / 255.0;
                for k in 0..3 {
                    px[i * 4 + k] = (c[k] * al).round() as u8;
                }
                px[i * 4 + 3] = (255.0 * al).round() as u8;
            }
        }
        self.blit(Pixels { w: S, h: S, bgra: px });
    }
    pub fn plate(&mut self, top: u32, bottom: u32) {
        self.paint_face(2.0, self.s - 2.0, top, bottom);
    }
    /// A band across the top of the face (calendar header).
    pub fn band(&mut self, height: f32, c: u32) {
        self.paint_face(2.0, 2.0 + height, c, c);
    }
    fn blit(&mut self, p: Pixels) {
        if let Some(img) = Img::from_pixels(p) {
            self.g.blit_exact(&img, 0, 0);
        }
    }
    /// Centre-cropped square of `src` filling the tile, clipped to the face.
    pub fn cover(&mut self, src: &Img) {
        let Some(mut g) = Gfx::new(S, S) else { return };
        g.clear(0);
        let side = src.w.min(src.h) as f32;
        let (sx, sy) = ((src.w as f32 - side) / 2.0, (src.h as f32 - side) / 2.0);
        let s = self.s;
        g.image_quad_src(src, [(0.0, 0.0), (s, 0.0), (0.0, s)], (sx, sy, side, side), 1.0);
        let mut p = g.to_pixels();
        for (px, m) in p.bgra.chunks_exact_mut(4).zip(face_mask()) {
            for v in px {
                *v = (*v as u32 * m as u32 / 255) as u8;
            }
        }
        self.blit(p);
    }
    /// One line, centred vertically in the rect (align 0 left, 1 centre, 2 right).
    pub fn text(&mut self, t: &str, px: f32, bold: bool, c: u32, x: f32, y: f32, w: f32, h: f32, align: i32) {
        let need = px * 1.4;
        let (y, h) = if h < need { (y - (need - h) / 2.0, need) } else { (y, h) };
        self.g.text(t, x, y, w, h, px, bold, align, true, false, c);
    }
    /// Wrapped lines, the block centred vertically.
    pub fn text_wrap(&mut self, t: &str, px: f32, bold: bool, c: u32, x: f32, y: f32, w: f32, h: f32, align: i32) {
        let line = px * 1.22;
        let mut lines = 1.0f32;
        let mut cur = String::new();
        for word in t.split(' ') {
            let next = if cur.is_empty() { word.to_string() } else { format!("{cur} {word}") };
            if !cur.is_empty() && self.g.measure(&next, px, bold) > w {
                lines += 1.0;
                cur = word.to_string();
            } else {
                cur = next;
            }
        }
        let block = (lines * line).min(h);
        self.g.text(t, x, y + (h - block) / 2.0, w, block + 2.0, px, bold, align, false, true, c);
    }
    /// Full-tile centred line (the most common C# `D(...)` call).
    pub fn mid(&mut self, t: &str, px: f32, bold: bool, c: u32, y: f32, h: f32) {
        let s = self.s;
        self.text(t, px, bold, c, 0.0, y, s, h, 1);
    }

    // ---- 64-unit canvas used by the C# GlyphWidget (scale 2 on the 128 px tile) ----
    pub fn canvas(&mut self, top: u32, bottom: u32) {
        self.plate(top, bottom);
    }
    fn k(&self) -> f32 {
        self.s / 64.0
    }
    pub fn dot(&mut self, c: u32, x: f32, y: f32, r: f32) {
        let k = self.k();
        self.g.fill_circle(x * k, y * k, r * k, c);
    }
    pub fn boxr(&mut self, c: u32, x: f32, y: f32, w: f32, h: f32, r: f32) {
        let k = self.k();
        self.g.fill_round(x * k, y * k, w * k, h * k, r * k, c);
    }
    pub fn frame(&mut self, c: u32, x: f32, y: f32, w: f32, h: f32, r: f32, wd: f32) {
        let k = self.k();
        self.g.stroke_round(x * k, y * k, w * k, h * k, r * k, wd * k, c);
    }
    pub fn stroke(&mut self, c: u32, wd: f32, p: &[Pt]) {
        let k = self.k();
        let v: Vec<Pt> = p.iter().map(|p| (p.0 * k, p.1 * k)).collect();
        self.g.polyline(&v, wd * k, c);
    }
    pub fn poly(&mut self, c: u32, p: &[Pt]) {
        let k = self.k();
        let v: Vec<Pt> = p.iter().map(|p| (p.0 * k, p.1 * k)).collect();
        self.g.fill_poly(&v, c);
    }
    pub fn circle(&mut self, c: u32, x: f32, y: f32, r: f32, wd: f32) {
        let k = self.k();
        self.g.stroke_circle(x * k, y * k, r * k, wd * k, c);
    }
    pub fn arc64(&mut self, c: u32, x: f32, y: f32, r: f32, start: f32, sweep: f32, wd: f32) {
        let k = self.k();
        self.g.arc(x * k, y * k, r * k, start, sweep, wd * k, c);
    }
    pub fn ring64(&mut self, c: u32, wd: f32, radius: f32, frac: f32, track: u32) {
        self.circle(track, 32.0, 32.0, radius, wd);
        if frac > 0.002 {
            self.arc64(c, 32.0, 32.0, radius, -90.0, 360.0 * frac.min(1.0), wd);
        }
    }
    /// Centred bold line; `y` is the middle of the line (C# GlyphWidget.Label).
    pub fn label(&mut self, t: &str, px: f32, c: u32, y: f32) {
        let k = self.k();
        let t = super::os::clean(t);
        self.text(&t, px * k, true, c, 0.0, (y - px) * k, self.s, px * 2.0 * k, 1);
    }
}
