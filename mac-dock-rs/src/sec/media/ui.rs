//! Shared Now Playing drawing: cover, visualizer, transport glyphs, the island media card and pinned strip (C#
//! IslandMedia.cs, IslandNowStrip.cs) and the lyric line in the playing pill (IslandLyrics.cs).
use super::{audio, feed, lyrics};
use crate::gfx::*;
use std::cell::RefCell;
use std::sync::{Arc, OnceLock};
use std::time::Instant;

pub type R = (f32, f32, f32, f32);

pub fn white(a: f32) -> u32 {
    with_alpha(0xFFFFFFFF, a)
}
pub fn gray(a: f32) -> u32 {
    with_alpha(0x96FFFFFF, a)
}
pub fn inside(r: R, x: f32, y: f32) -> bool {
    x >= r.0 && x < r.0 + r.2 && y >= r.1 && y < r.1 + r.3
}
pub fn around(cx: f32, cy: f32, w: f32, h: f32) -> R {
    (cx - w / 2.0, cy - h / 2.0, w, h)
}

pub fn clock() -> f64 {
    static T: OnceLock<Instant> = OnceLock::new();
    T.get_or_init(Instant::now).elapsed().as_secs_f64()
}

pub fn time_text(seconds: f64) -> String {
    let t = seconds.max(0.0) as u64;
    if t >= 3600 {
        format!("{}:{:02}:{:02}", t / 3600, t / 60 % 60, t % 60)
    } else {
        format!("{}:{:02}", t / 60, t % 60)
    }
}

// ---------- cover ----------

struct Cover {
    art: Arc<feed::Art>,
    side: i32,
    radius: i32,
    img: Img,
}
thread_local! {
    static COVERS: RefCell<Vec<Cover>> = RefCell::new(Vec::new());
}

// Centre square of the cover, resampled to `side` px with anti-aliased round corners.
fn rounded(art: &feed::Art, side: i32, radius: f32) -> Option<Img> {
    let from = art.w.min(art.h);
    let (ox, oy) = ((art.w - from) / 2, (art.h - from) / 2);
    let k = from as f32 / side as f32;
    let mut out = vec![0u8; (side * side * 4) as usize];
    for y in 0..side {
        let sy = (oy as f32 + (y as f32 + 0.5) * k - 0.5).clamp(0.0, (art.h - 1) as f32);
        let (y0, fy) = (sy as i32, sy.fract());
        let y1 = (y0 + 1).min(art.h - 1);
        for x in 0..side {
            let (px, py) = (x as f32 + 0.5, y as f32 + 0.5);
            let dx = (radius - px).max(px - (side as f32 - radius)).max(0.0);
            let dy = (radius - py).max(py - (side as f32 - radius)).max(0.0);
            let cover = if dx > 0.0 && dy > 0.0 { (radius - (dx * dx + dy * dy).sqrt() + 0.5).clamp(0.0, 1.0) } else { 1.0 };
            if cover <= 0.0 {
                continue;
            }
            let sx = (ox as f32 + (x as f32 + 0.5) * k - 0.5).clamp(0.0, (art.w - 1) as f32);
            let (x0, fx) = (sx as i32, sx.fract());
            let x1 = (x0 + 1).min(art.w - 1);
            let at = |x: i32, y: i32, c: usize| art.bgra[(y * art.w + x) as usize * 4 + c] as f32;
            for c in 0..4 {
                let top = at(x0, y0, c) * (1.0 - fx) + at(x1, y0, c) * fx;
                let low = at(x0, y1, c) * (1.0 - fx) + at(x1, y1, c) * fx;
                out[(y * side + x) as usize * 4 + c] = ((top * (1.0 - fy) + low * fy) * cover) as u8;
            }
        }
    }
    Img::from_pixels(Pixels { w: side, h: side, bgra: out })
}

pub fn draw_art(g: &mut Gfx, art: Option<&Arc<feed::Art>>, r: R, radius: f32, alpha: f32) {
    let side = r.2.round().max(1.0) as i32;
    let Some(art) = art else {
        g.fill_round(r.0, r.1, r.2, r.3, radius, with_alpha(0x2EFFFFFF, alpha));
        g.text("\u{266B}", r.0, r.1, r.2, r.3, (r.3 * 0.45).max(12.0), false, 1, true, false, gray(alpha));
        return;
    };
    COVERS.with(|c| {
        let mut c = c.borrow_mut();
        let rad = radius.round() as i32;
        let at = c.iter().position(|e| Arc::ptr_eq(&e.art, art) && e.side == side && e.radius == rad);
        let at = match at {
            Some(i) => i,
            None => {
                let Some(img) = rounded(art, side, radius) else { return };
                if c.len() >= 4 {
                    c.remove(0);
                }
                c.push(Cover { art: art.clone(), side, radius: rad, img });
                c.len() - 1
            }
        };
        g.image(&c[at].img, r.0, r.1, side as f32, side as f32, alpha);
    });
}

// ---------- visualizer ----------

#[derive(Default)]
struct Vis {
    bars: [f32; 5],
    at: f64,
    peak_at: f64,
    peak: f32,
}
thread_local! {
    static VIS: RefCell<Vis> = RefCell::new(Vis::default());
}

/// Five bars following the real output peak, tinted from the cover. True while they still move (draw another frame).
pub fn draw_visualizer(g: &mut Gfx, r: R, alpha: f32) -> bool {
    let info = feed::info();
    let playing = info.as_ref().map(|i| i.playing).unwrap_or(false);
    let tint = info.and_then(|i| i.art.map(|a| a.tint)).unwrap_or(0xFFFFFFFF);
    VIS.with(|v| {
        let mut v = v.borrow_mut();
        let t = clock();
        let step = (t - v.at).clamp(0.0, 0.05);
        v.at = t;
        if t - v.peak_at >= 0.025 {
            v.peak_at = t;
            v.peak = if playing { audio::peak() } else { 0.0 };
        }
        let peak = if v.peak < 0.0 { 0.5 } else { v.peak }; // no meter: plain animation
        let level = if playing { 0.35 + 0.65 * (peak.min(1.0) as f64).sqrt() } else { 0.0 };
        // The same attack and release per 25 ms, spread over however many frames fit in it.
        let rise = (1.0 - 0.4f64.powf(step / 0.025)) as f32;
        let fall = (1.0 - 0.75f64.powf(step / 0.025)) as f32;
        let slot = r.2 / 5.0;
        let bw = (slot * 0.58).max(2.0);
        let mut moving = playing;
        for i in 0..5 {
            let fi = i as f64;
            let wob = 0.35 + 0.65 * (t * (5.3 + fi * 1.7) + fi * 2.1).sin().abs();
            let mid = 1.0 - (fi - 2.0).abs() * 0.16;
            let target = (level * wob * mid) as f32;
            let b = v.bars[i];
            v.bars[i] += (target - b) * if target > b { rise } else { fall };
            moving |= v.bars[i] > 0.01;
            let h = (v.bars[i] * r.3).max(bw);
            g.fill_round(r.0 + i as f32 * slot, r.1 + (r.3 - h) / 2.0, bw, h, bw / 2.0, with_alpha(tint, alpha));
        }
        moving
    })
}

// ---------- glyphs ----------

#[derive(Clone, Copy)]
pub enum Glyph {
    Play,
    Pause,
    Forward,
    Backward,
}

/// C# IslandGlyphs transport symbols, centred in a 24-unit box.
pub fn glyph(g: &mut Gfx, which: Glyph, cx: f32, cy: f32, k: f32, c: u32) {
    let tri = |g: &mut Gfx, x: f32, w: f32, half: f32| g.fill_poly(&[(cx + x * k, cy - half * k), (cx + (x + w) * k, cy), (cx + x * k, cy + half * k)], c);
    match which {
        Glyph::Play => tri(g, -6.0, 15.0, 9.0),
        Glyph::Pause => {
            for x in [-7.0, 2.0] {
                g.fill_round(cx + x * k, cy - 9.0 * k, 5.0 * k, 18.0 * k, 1.8 * k, c);
            }
        }
        Glyph::Forward => {
            tri(g, -11.0, 11.0, 7.0);
            tri(g, 0.0, 11.0, 7.0);
        }
        Glyph::Backward => {
            tri(g, 11.0, -11.0, 7.0);
            tri(g, 0.0, -11.0, 7.0);
        }
    }
}

// ---------- media card ----------

/// Height of the media card (C# MediaCardH).
pub fn card_height(s: f32) -> f32 {
    (if feed::timeline().is_some() { 90.0 } else { 74.0 }) * s + 6.0
}

pub struct CardRects {
    pub scrub: Option<R>,
    pub prev: R,
    pub play: R,
    pub next: R,
}

/// Where the card's controls are inside `r` (also used for hit testing).
pub fn card_rects(r: R, s: f32) -> CardRects {
    let t = feed::timeline();
    let content = if t.is_some() { 84.0 } else { 70.0 } * s;
    let ay = r.1 + ((r.3 - content) / 2.0).max(2.0);
    let mut cy = ay + 38.0 * s;
    let scrub = t.map(|t| {
        let (lab, lh) = (42.0 * s, 18.0 * s);
        let bar = (r.0 + 10.0 + lab, cy + lh / 2.0 - 10.0 * s, r.2 - 20.0 - 2.0 * lab, 20.0 * s);
        cy += lh - 2.0 * s;
        (bar, t.can_seek)
    });
    let (by, mx) = (cy + 14.0 * s, r.0 + r.2 / 2.0);
    let button = |dx: f32| around(mx + dx * s, by, 40.0 * s, 30.0 * s);
    CardRects { scrub: scrub.map(|x| x.0), prev: button(-52.0), play: button(0.0), next: button(52.0) }
}

/// The card's content inside `r` (its frame is the caller's). True while the visualizer moves.
pub fn draw_card(g: &mut Gfx, r: R, s: f32, alpha: f32) -> bool {
    let Some(m) = feed::info() else {
        g.text("Nothing is playing", r.0, r.1, r.2, r.3, 12.0 * s, false, 1, true, false, gray(alpha));
        return false;
    };
    let t = feed::timeline();
    let rects = card_rects(r, s);
    let content = if t.is_some() { 84.0 } else { 70.0 } * s;
    let ay = r.1 + ((r.3 - content) / 2.0).max(2.0);
    let (art, ax) = (36.0 * s, r.0 + 10.0);
    draw_art(g, m.art.as_ref(), (ax, ay, art, art), 9.0 * s, alpha);
    let (tx, vw) = (ax + art + 10.0 * s, 28.0 * s);
    let tw = r.0 + r.2 - tx - vw - 18.0;
    g.text(&m.title, tx, ay, tw, 20.0 * s, 13.5 * s, true, 0, true, false, white(alpha));
    g.text(&m.artist, tx, ay + 18.0 * s, tw, 18.0 * s, 12.0 * s, false, 0, true, false, gray(alpha));
    let moving = draw_visualizer(g, (r.0 + r.2 - 10.0 - vw, ay + art / 2.0 - 10.0 * s, vw, 20.0 * s), alpha);
    if let (Some(t), Some(bar)) = (t, rects.scrub) {
        let (lab, lh) = (42.0 * s, 18.0 * s);
        let mid = bar.1 + bar.3 / 2.0;
        let pos = t.now();
        g.text(&time_text(pos), r.0 + 10.0, mid - lh / 2.0, lab, lh, 12.0 * s, false, 0, true, false, gray(alpha));
        g.text(&format!("-{}", time_text(t.duration - pos)), r.0 + r.2 - 10.0 - lab, mid - lh / 2.0, lab, lh, 12.0 * s, false, 2, true, false, gray(alpha));
        let th = 5.0 * s;
        g.fill_round(bar.0, mid - th / 2.0, bar.2, th, th / 2.0, with_alpha(0x38FFFFFF, alpha));
        let fw = bar.2 * (pos / t.duration).clamp(0.0, 1.0) as f32;
        if fw > 1.0 {
            g.fill_round(bar.0, mid - th / 2.0, fw.max(th), th, th / 2.0, with_alpha(0xD2FFFFFF, alpha));
        }
    }
    let k = s * 0.85;
    let mid_play = if m.playing { Glyph::Pause } else { Glyph::Play };
    for (rc, which, scale) in [(rects.prev, Glyph::Backward, 0.8), (rects.play, mid_play, 0.95), (rects.next, Glyph::Forward, 0.8)] {
        glyph(g, which, rc.0 + rc.2 / 2.0, rc.1 + rc.3 / 2.0, scale * k, white(alpha));
    }
    moving
}

/// A click on the card: transport, seek, or (anywhere else) the expanded Now Playing. True = handled.
pub fn click_card(x: f32, y: f32, r: R, s: f32) -> bool {
    if feed::info().is_none() {
        return false;
    }
    let c = card_rects(r, s);
    if inside(c.prev, x, y) {
        feed::previous();
    } else if inside(c.play, x, y) {
        feed::toggle_play_pause();
    } else if inside(c.next, x, y) {
        feed::next();
    } else if let (Some(bar), Some(t)) = (c.scrub.filter(|b| inside(*b, x, y)), feed::timeline().filter(|t| t.can_seek)) {
        feed::seek(((x - bar.0) / bar.2).clamp(0.0, 1.0) as f64 * t.duration);
    } else {
        super::open_now_playing();
    }
    true
}

// ---------- lyric text ----------

pub const LEAD: f64 = 0.2; // seconds: shown slightly early
pub const SLIDE: f64 = 0.45; // length of a line change
pub const DIM: f32 = 0.4; // opacity and size of the lines not being sung
pub const SMALL: f32 = 0.86;

pub fn ease(x: f64) -> f64 {
    let x = x.clamp(0.0, 1.0);
    x * x * (3.0 - 2.0 * x)
}
pub fn shown(line: &str) -> &str {
    if line.is_empty() { "\u{266A}" } else { line }
}

/// One line of text as a white image, so it can be scaled and slid smoothly.
pub fn text_image(text: &[String], w: f32, line_h: f32, size: f32, center: bool) -> Option<Img> {
    let mut g = Gfx::new(w.ceil() as i32, (line_h * text.len() as f32).ceil() as i32)?;
    g.clear(0);
    for (i, t) in text.iter().enumerate() {
        g.text(t, 0.0, i as f32 * line_h, w.ceil(), line_h.ceil(), size, true, if center { 1 } else { 0 }, true, false, 0xFFFFFFFF);
    }
    Img::from_gfx(&g)
}

struct PillText {
    key: (String, i32),
    width: f32,
    img: Img,
}
thread_local! {
    static PILL: RefCell<Vec<PillText>> = RefCell::new(Vec::new());
}

/// The current line between the cover and the bars of the playing pill. A new one rises from below, growing and
/// brightening, as the old one leaves upwards. False = no timed lyrics, draw nothing; Some frames keep animating.
pub fn draw_pill_lyric(g: &mut Gfx, r: R, s: f32, alpha: f32) -> bool {
    if !super::card_on() || !super::pill_lyrics_on() {
        return false;
    }
    let (Some(m), Some(t)) = (feed::info(), feed::timeline()) else { return false };
    let Some(l) = super::lyrics_for(&m) else { return false };
    if l.state != lyrics::Kind::Synced {
        return false;
    }
    let pos = t.now() + LEAD;
    let i = l.line_at(pos);
    let since = i.map(|i| pos - l.lines[i].time).unwrap_or(1.0);
    let k = ease(since / SLIDE) as f32;
    g.clip(r.0 as i32, r.1 as i32, r.2.ceil() as i32, r.3.ceil() as i32);
    if k < 1.0 {
        if let Some(i) = i.filter(|&i| i > 0) {
            pill_line(g, r, s, &l, Some(i - 1), -k * r.3, 1e9, alpha * (1.0 - k), 1.0 - (1.0 - SMALL) * k);
        }
    }
    pill_line(g, r, s, &l, i, (1.0 - k) * r.3, since, alpha * (DIM + (1.0 - DIM) * k), SMALL + (1.0 - SMALL) * k);
    g.unclip();
    true
}

// A line too long for the pill pans across while it is sung.
#[allow(clippy::too_many_arguments)]
fn pill_line(g: &mut Gfx, r: R, s: f32, l: &lyrics::Lyrics, i: Option<usize>, dy: f32, since: f64, alpha: f32, scale: f32) {
    let text = shown(i.map(|i| l.lines[i].text.as_str()).unwrap_or("")).to_string();
    let size = 12.7 * s;
    let key = (text.clone(), (size * 10.0) as i32);
    PILL.with(|p| {
        let mut p = p.borrow_mut();
        let at = match p.iter().position(|e| e.key == key) {
            Some(a) => a,
            None => {
                let width = g.measure(&text, size, true) + 2.0;
                let Some(img) = text_image(&[text.clone()], width, r.3, size, false) else { return };
                if p.len() >= 4 {
                    p.remove(0);
                }
                p.push(PillText { key: key.clone(), width, img });
                p.len() - 1
            }
        };
        let e = &p[at];
        let over = e.width - r.2;
        let x = if over <= 0.0 {
            r.0 - over / 2.0
        } else {
            let length = match i {
                Some(i) if i + 1 < l.lines.len() => l.lines[i + 1].time - l.lines[i].time,
                _ => 5.0,
            };
            r.0 - over * ((since - 0.8) / (length - 1.6).max(1.0)).clamp(0.0, 1.0) as f32
        };
        let (cx, cy) = (r.0 + r.2 / 2.0, r.1 + dy + r.3 / 2.0);
        let (w, h) = (e.img.w as f32, e.img.h as f32);
        g.image(&e.img, cx + (x - cx) * scale, cy - h * scale / 2.0, w * scale, h * scale, alpha);
    });
}
