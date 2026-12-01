//! The expanded Now Playing, laid out like iOS (C# IslandNowPlaying.cs, IslandShuffle.cs, IslandSheetViews1.cs) with
//! the Apple Music-style lyrics list (IslandLyrics.cs) scrolled by wheel, touchpad or drag (IslandLyricScroll.cs),
//! and the Sound Output page. Its own window (section id range), paced by DwmFlush only while something moves.
use super::ui::*;
use super::{audio, feed, lyrics};
use crate::gfx::*;
use crate::util::Spring;
use std::cell::RefCell;
use std::sync::atomic::{AtomicBool, AtomicIsize, Ordering};
use std::sync::Arc;
use windows::Win32::Foundation::*;
use windows::Win32::Graphics::Dwm::DwmFlush;
use windows::Win32::Graphics::Gdi::ScreenToClient;
use windows::Win32::UI::Input::KeyboardAndMouse::*;
use windows::Win32::UI::WindowsAndMessaging::*;

const WM_FRAME_MEDIA: u32 = WM_APP + 0x61;
const TIMER: usize = 1100; // section index 1
const W: f32 = 420.0; // design units, the same as every C# sheet
const H: f32 = 500.0;
const HEADER: f32 = 48.0;
const RADIUS: f32 = 34.0;
const INSET: f32 = 16.0;
const PINK: u32 = 0xFFFF375F;
const PAGE_SPRING: f32 = 19.0;
const LIST_SPRING: f32 = 20.0;
const RESUME: f64 = 3.0; // seconds at rest before the list follows the song again

static HWND_: AtomicIsize = AtomicIsize::new(0);
static ANIMATING: AtomicBool = AtomicBool::new(false);
static PENDING: AtomicBool = AtomicBool::new(false);

#[derive(Clone)]
enum Act {
    Close,
    Back,
    Lyrics,
    Star,
    Prev,
    Play,
    Next,
    Shuffle,
    Repeat,
    Outputs,
    Choose(String),
    SoundSettings,
    SeekTo(f64),
}

#[derive(Clone, Copy)]
enum Drag {
    None,
    Scrub(R),
    Volume(R),
    Lyrics,
}

struct Measured {
    of: Arc<lyrics::Lyrics>,
    width: f32,
    wrapped: Vec<Vec<String>>,
    tops: Vec<f32>, // each line's offset in the list; the last entry is the total height
    images: Vec<Option<Img>>,
}

struct Sheet {
    hwnd: HWND,
    s: f32,
    x: i32,
    y: i32,
    open: Spring,
    closing: bool,
    outputs_page: bool,
    list_scroll: f32,
    hits: Vec<(R, Act)>,
    pointer: (f32, f32),
    drag: Drag,
    last: f64,
    // lyrics layout
    morph: Spring,
    placed_morph: bool,
    kept: Option<(String, Arc<lyrics::Lyrics>)>,
    measured: Option<Measured>,
    scrub_rect: Option<R>,
    volume_rect: Option<R>,
    scrub_at: f64,
    // lyric scrolling
    area: Option<R>,
    scroll: Spring,
    placed: bool,
    min: f32,
    max: f32,
    hand_target: f32,
    hand_at: f64,
    fling: f32,
    held: bool,
    dragging: bool,
    press_y: f32,
    drag_from: f32,
    drag_speed: f32,
    drag_t: f64,
    drag_y: f32,
}

thread_local! {
    static SHEET: RefCell<Option<Sheet>> = const { RefCell::new(None) };
}

fn with(f: impl FnOnce(&mut Sheet)) {
    SHEET.with(|c| {
        if let Ok(mut g) = c.try_borrow_mut() {
            if let Some(s) = g.as_mut() {
                f(s);
            }
        }
    });
}

/// Opens (or closes, when already open) the sheet at the top centre of the screen.
pub fn toggle() {
    let old = HWND(HWND_.load(Ordering::SeqCst) as *mut _);
    if !old.is_invalid() {
        with(|s| s.close());
        return;
    }
    let s = crate::app().scale;
    let sw = unsafe { GetSystemMetrics(SM_CXSCREEN) };
    let (w, h) = ((W * s) as i32, (H * s) as i32);
    let (x, y) = ((sw - w) / 2, (8.0 * s) as i32);
    let hwnd = crate::win::create(crate::ext::ID_MEDIA, true, true, false, false, x, y, w, h);
    if hwnd.is_invalid() {
        return;
    }
    HWND_.store(hwnd.0 as isize, Ordering::SeqCst);
    let mut open = Spring::new(0.0);
    open.goal = 1.0;
    SHEET.with(|c| {
        *c.borrow_mut() = Some(Sheet {
            hwnd, s, x, y, open, closing: false, outputs_page: false, list_scroll: 0.0, hits: vec![], pointer: (-1.0, -1.0), drag: Drag::None, last: clock(),
            morph: Spring::new(0.0), placed_morph: false, kept: None, measured: None, scrub_rect: None, volume_rect: None, scrub_at: 0.0,
            area: None, scroll: Spring::new(0.0), placed: false, min: 0.0, max: 0.0, hand_target: 0.0, hand_at: -100.0, fling: 0.0,
            held: false, dragging: false, press_y: 0.0, drag_from: 0.0, drag_speed: 0.0, drag_t: 0.0, drag_y: 0.0,
        })
    });
    audio::refresh_outputs(true);
    feed::wake();
    start_pacer(hwnd.0 as isize);
    with(|s| s.draw());
    unsafe {
        let _ = ShowWindow(hwnd, SW_SHOW);
        let _ = SetForegroundWindow(hwnd);
        SetTimer(Some(hwnd), TIMER, 200, None);
    }
}

// One DwmFlush per frame (the monitor's native refresh) while ANIMATING; parked otherwise. Ends with the window.
fn start_pacer(h: isize) {
    PENDING.store(false, Ordering::SeqCst);
    std::thread::spawn(move || {
        while HWND_.load(Ordering::SeqCst) == h {
            if !ANIMATING.load(Ordering::SeqCst) {
                std::thread::sleep(std::time::Duration::from_millis(30));
                continue;
            }
            unsafe {
                if DwmFlush().is_err() {
                    std::thread::sleep(std::time::Duration::from_millis(8));
                }
                if !PENDING.swap(true, Ordering::SeqCst) {
                    let _ = PostMessageW(Some(HWND(h as *mut _)), WM_FRAME_MEDIA, WPARAM(0), LPARAM(0));
                }
            }
        }
    });
}

pub unsafe fn proc(h: HWND, m: u32, wp: WPARAM, lp: LPARAM) -> LRESULT {
    let at = || ((lp.0 & 0xFFFF) as i16 as f32, ((lp.0 >> 16) & 0xFFFF) as i16 as f32);
    match m {
        WM_FRAME_MEDIA => {
            PENDING.store(false, Ordering::SeqCst);
            with(|s| s.draw());
        }
        WM_TIMER => {
            if !ANIMATING.load(Ordering::SeqCst) {
                with(|s| s.draw());
            }
        }
        WM_LBUTTONDOWN => {
            SetCapture(h);
            let p = at();
            with(|s| s.press(p));
        }
        WM_MOUSEMOVE => {
            let p = at();
            let mut e = TRACKMOUSEEVENT { cbSize: std::mem::size_of::<TRACKMOUSEEVENT>() as u32, dwFlags: TME_LEAVE, hwndTrack: h, dwHoverTime: 0 };
            let _ = TrackMouseEvent(&mut e);
            with(|s| s.moved(p));
        }
        0x02A3 /* WM_MOUSELEAVE */ => with(|s| {
            s.pointer = (-1.0, -1.0);
            s.draw();
        }),
        WM_LBUTTONUP => {
            let p = at();
            let mut act = None;
            with(|s| act = s.release(p));
            let _ = ReleaseCapture();
            if let Some(a) = act {
                run(a);
            }
        }
        WM_MOUSEWHEEL => {
            let delta = ((wp.0 >> 16) & 0xFFFF) as i16 as f32;
            let (x, y) = at();
            let mut p = POINT { x: x as i32, y: y as i32 };
            let _ = ScreenToClient(h, &mut p);
            with(|s| s.wheel(delta, (p.x as f32, p.y as f32)));
        }
        WM_KEYDOWN if wp.0 == 0x1B => with(|s| s.close()),
        WM_ACTIVATE if wp.0 & 0xFFFF == 0 => with(|s| s.close()),
        WM_DESTROY => {
            HWND_.store(0, Ordering::SeqCst);
            ANIMATING.store(false, Ordering::SeqCst);
            SHEET.with(|c| {
                if let Ok(mut g) = c.try_borrow_mut() {
                    *g = None;
                }
            });
        }
        _ => return DefWindowProcW(h, m, wp, lp),
    }
    // destroy outside the borrow, once the closing animation has finished
    let mut done = false;
    with(|s| done = s.closing && s.open.v < 0.03);
    if done {
        let _ = DestroyWindow(h);
    }
    LRESULT(0)
}

fn run(a: Act) {
    match a {
        Act::Close => with(|s| s.close()),
        Act::Back => with(|s| {
            s.outputs_page = false;
            s.placed = false;
        }),
        Act::Lyrics => super::toggle_lyrics(),
        Act::Star => super::favorite_toggle(),
        Act::Prev => feed::previous(),
        Act::Play => feed::toggle_play_pause(),
        Act::Next => feed::next(),
        Act::Shuffle => feed::toggle_shuffle(),
        Act::Repeat => feed::cycle_repeat(),
        Act::Outputs => {
            audio::refresh_outputs(true);
            with(|s| {
                s.outputs_page = true;
                s.list_scroll = 0.0;
                s.area = None;
            });
        }
        Act::Choose(id) => audio::choose_output(&id),
        Act::SoundSettings => {
            with(|s| s.close());
            unsafe {
                windows::Win32::UI::Shell::ShellExecuteW(None, windows::core::w!("open"), windows::core::w!("ms-settings:sound"), None, None, SW_SHOWNORMAL);
            }
        }
        Act::SeekTo(t) => {
            feed::seek(t);
            with(|s| s.hand_at = -100.0);
        }
    }
    with(|s| s.draw());
}

fn mix(a: f32, b: f32, k: f32) -> f32 {
    a + (b - a) * k
}
fn between(a: R, b: R, k: f32) -> R {
    (mix(a.0, b.0, k), mix(a.1, b.1, k), mix(a.2, b.2, k), mix(a.3, b.3, k))
}
fn wrap(g: &mut Gfx, text: &str, width: f32, size: f32) -> Vec<String> {
    let mut out: Vec<String> = vec![];
    let mut line = String::new();
    for word in text.split_whitespace() {
        let next = if line.is_empty() { word.to_string() } else { format!("{} {}", line, word) };
        if !line.is_empty() && g.measure(&next, size, true) > width {
            out.push(std::mem::replace(&mut line, word.to_string()));
        } else {
            line = next;
        }
    }
    out.push(line);
    out
}

impl Sheet {
    fn close(&mut self) {
        if !self.closing {
            self.closing = true;
            self.open.goal = 0.0;
            ANIMATING.store(true, Ordering::SeqCst);
        }
    }

    fn hot(&self, r: R) -> bool {
        inside(r, self.pointer.0, self.pointer.1)
    }

    fn press(&mut self, p: (f32, f32)) {
        self.pointer = p;
        if let Some(r) = self.scrub_rect.filter(|r| inside(*r, p.0, p.1)) {
            self.drag = Drag::Scrub(r);
            self.scrub_at = ((p.0 - r.0) / r.2).clamp(0.0, 1.0) as f64;
        } else if let Some(r) = self.volume_rect.filter(|r| inside(*r, p.0, p.1)) {
            self.drag = Drag::Volume(r);
            audio::set_volume((p.0 - r.0) / r.2);
        } else if self.area.map(|r| inside(r, p.0, p.1)).unwrap_or(false) {
            self.drag = Drag::Lyrics;
            self.held = true;
            self.dragging = false;
            self.press_y = p.1;
            self.drag_y = p.1;
            if self.fling != 0.0 {
                self.fling = 0.0;
                self.hand_target = self.scroll.v;
                self.dragging = true; // catching a glide is not a tap
            }
        }
        self.draw();
    }

    // The first touch takes the list from wherever it is.
    fn take(&mut self) {
        if clock() - self.hand_at >= RESUME {
            self.hand_target = self.scroll.v;
        }
        self.hand_at = clock();
    }
    fn within(&self, v: f32) -> f32 {
        v.min(self.max).max(self.min)
    }
    fn snap(&mut self, v: f32) {
        self.scroll = Spring::new(v);
    }

    fn moved(&mut self, p: (f32, f32)) {
        self.pointer = p;
        match self.drag {
            Drag::Scrub(r) => self.scrub_at = ((p.0 - r.0) / r.2).clamp(0.0, 1.0) as f64,
            Drag::Volume(r) => audio::set_volume((p.0 - r.0) / r.2),
            Drag::Lyrics if self.held => {
                if !self.dragging && (p.1 - self.press_y).abs() < 5.0 * self.s {
                    return;
                }
                if !self.dragging || self.drag_t == 0.0 {
                    self.take();
                    self.drag_from = self.scroll.v;
                    self.press_y = p.1;
                    self.drag_speed = 0.0;
                    self.drag_t = clock();
                    self.drag_y = p.1;
                }
                self.dragging = true;
                let now = clock();
                let dt = now - self.drag_t;
                if dt >= 0.008 {
                    self.drag_speed = self.drag_speed * 0.4 + 0.6 * ((self.drag_y - p.1) as f64 / dt) as f32;
                    self.drag_t = now;
                    self.drag_y = p.1;
                }
                self.hand_target = self.within(self.drag_from - (p.1 - self.press_y));
                self.snap(self.hand_target);
                self.hand_at = now;
            }
            _ => {}
        }
        if !ANIMATING.load(Ordering::SeqCst) || !matches!(self.drag, Drag::None) {
            self.draw();
        }
    }

    fn release(&mut self, p: (f32, f32)) -> Option<Act> {
        self.pointer = p;
        let drag = std::mem::replace(&mut self.drag, Drag::None);
        match drag {
            Drag::Scrub(_) => {
                if let Some(t) = feed::timeline() {
                    feed::seek(self.scrub_at * t.duration);
                }
                self.draw();
                return None;
            }
            Drag::Volume(_) => return None,
            Drag::Lyrics => {
                let was = self.dragging;
                if was {
                    self.fling = if clock() - self.drag_t < 0.08 { self.drag_speed.clamp(-3000.0, 3000.0) } else { 0.0 };
                    self.hand_at = clock();
                }
                self.held = false;
                self.dragging = false;
                self.drag_t = 0.0;
                if was {
                    self.draw();
                    return None;
                }
            }
            Drag::None => {}
        }
        self.hits.iter().find(|h| inside(h.0, p.0, p.1)).map(|h| h.1.clone())
    }

    fn wheel(&mut self, delta: f32, p: (f32, f32)) {
        if self.outputs_page {
            self.list_scroll -= delta / 120.0 * 44.0 * self.s;
        } else if self.area.map(|r| inside(r, p.0, p.1)).unwrap_or(false) {
            self.take();
            self.fling = 0.0;
            self.hand_target = self.within(self.hand_target - delta / 120.0 * 64.0 * self.s);
        } else {
            return;
        }
        self.draw();
    }

    // Moves the list one frame; `follow` is where the song wants it (plain lyrics have no such place).
    fn step_scroll(&mut self, dt: f32, follow: Option<f32>) -> (f32, bool) {
        let now = clock();
        if self.dragging {
            return (self.scroll.v, true);
        }
        if self.fling != 0.0 {
            self.hand_target = self.within(self.hand_target + self.fling * dt);
            self.fling *= (-4.0 * dt).exp();
            if self.fling.abs() < 12.0 || self.hand_target <= self.min || self.hand_target >= self.max {
                self.fling = 0.0;
            }
            self.snap(self.hand_target);
            self.hand_at = now;
            return (self.scroll.v, true);
        }
        let by_hand = follow.is_none() || now - self.hand_at < RESUME;
        let target = match follow {
            Some(f) if !by_hand => f,
            _ => self.within(self.hand_target),
        };
        self.scroll.goal = target;
        self.scroll.step_zeta(dt, if by_hand { 18.0 } else { LIST_SPRING * 0.6 }, 1.0);
        let moving = (self.scroll.v - target).abs() >= 0.3 || self.scroll.vel.abs() >= 1.2;
        if !moving {
            self.snap(target);
        }
        (self.scroll.v, moving)
    }

    fn draw(&mut self) {
        let now = clock();
        let dt = (now - self.last).clamp(0.001, 0.05) as f32;
        // a frame after an idle spell starts gently
        let dt = if ANIMATING.load(Ordering::SeqCst) { dt } else { 0.008 };
        self.last = now;
        let mut moving = self.open.step_zeta(dt, 22.0, 1.0);
        let k = self.open.v.clamp(0.0, 1.0);
        let s = self.s;
        let (w, h) = ((W * s) as i32, (H * s) as i32);
        let Some(mut g) = Gfx::new(w, h) else { return };
        g.clear(0);
        let (w, h) = (w as f32, h as f32);
        g.fill_round(0.0, 0.0, w, h, RADIUS * s, 0xFF000000);
        g.stroke_round(0.5, 0.5, w - 1.0, h - 1.0, RADIUS * s, 1.0, 0x26FFFFFF);
        self.hits.clear();
        self.scrub_rect = None;
        self.volume_rect = None;
        self.header(&mut g);
        let body = (0.0, HEADER * s, w, h - HEADER * s);
        if self.outputs_page {
            self.area = None;
            self.draw_outputs(&mut g, body);
        } else {
            moving |= self.draw_now(&mut g, body, dt);
        }
        ANIMATING.store(moving, Ordering::SeqCst);
        let slide = ((1.0 - k) * 24.0 * s) as i32;
        g.present_layered(self.hwnd, self.x, self.y - slide, (k * 255.0) as u8);
    }

    fn header(&mut self, g: &mut Gfx) {
        let s = self.s;
        let cy = 26.0 * s;
        let title = if self.outputs_page { "Sound Output" } else { "Now Playing" };
        if self.outputs_page {
            let r = around(28.0 * s, cy, 30.0 * s, 30.0 * s);
            g.fill_circle(28.0 * s, cy, 15.0 * s, if self.hot(r) { 0x42FFFFFF } else { 0x24FFFFFF });
            g.polyline(&[(30.0 * s, cy - 6.0 * s), (24.0 * s, cy), (30.0 * s, cy + 6.0 * s)], 2.0 * s, 0xFFFFFFFF);
            self.hits.push((r, Act::Back));
        } else {
            g.text("\u{266B}", 18.0 * s, cy - 11.0 * s, 22.0 * s, 22.0 * s, 17.0 * s, true, 1, true, false, PINK);
        }
        g.text(title, 50.0 * s, cy - 11.0 * s, 240.0 * s, 22.0 * s, 15.0 * s, true, 0, true, false, 0xFFFFFFFF);
        let cx = (W - 30.0) * s;
        let r = around(cx, cy, 30.0 * s, 30.0 * s);
        g.fill_circle(cx, cy, 14.0 * s, if self.hot(r) { 0x42FFFFFF } else { 0x24FFFFFF });
        let d = 4.5 * s;
        g.line(cx - d, cy - d, cx + d, cy + d, 1.8 * s, 0xFFFFFFFF);
        g.line(cx - d, cy + d, cx + d, cy - d, 1.8 * s, 0xFFFFFFFF);
        self.hits.push((r, Act::Close));
    }

    fn draw_now(&mut self, g: &mut Gfx, p: R, dt: f32) -> bool {
        let s = self.s;
        let Some(m) = feed::info() else {
            self.kept = None;
            self.area = None;
            g.text("Nothing is playing", p.0, p.1 + p.3 / 2.0 - 40.0 * s, p.2, 24.0 * s, 12.0 * s, false, 1, true, false, gray(1.0));
            return false;
        };
        audio::refresh_outputs(false);
        let words = if super::lyrics_on() { super::lyrics_for(&m) } else { None };
        let has = words.as_ref().map(|w| w.has()).unwrap_or(false);
        if let Some(w) = words.as_ref().filter(|w| w.has()) {
            self.kept = Some((m.title.clone(), w.clone()));
        } else if self.kept.as_ref().map(|k| k.0 != m.title).unwrap_or(false) {
            self.kept = None; // otherwise it stays on screen while it fades out
        }
        // The change between the two layouts, on a spring (about 350 ms, no bounce).
        let to = if has { 1.0 } else { 0.0 };
        if !self.placed_morph {
            self.placed_morph = true;
            self.morph = Spring::new(to);
        }
        self.morph.goal = to;
        let mut moving = self.morph.step_zeta(dt, PAGE_SPRING, 1.0);
        let k = self.morph.v.clamp(0.0, 1.0);

        let (left, w, cx, bottom) = (p.0 + 28.0 * s, p.2 - 56.0 * s, p.0 + p.2 / 2.0, p.1 + p.3);
        let note = if has { None } else { super::lyric_note(&m, words.as_deref()) };
        let title_top = bottom - 222.0 * s;
        let room = title_top - 10.0 * s - (p.1 + 4.0 * s) - if note.is_some() { 20.0 * s } else { 0.0 };
        let (big, small) = (w.min(room).max(60.0 * s), 52.0 * s);

        self.area = None;
        match self.kept.as_ref().map(|k| k.1.clone()) {
            Some(l) if k > 0.02 => {
                // The list fades in and rises into place.
                let (top, low) = (p.1 + 68.0 * s, bottom - 176.0 * s);
                let area = (left, top + ((1.0 - k) * 40.0 * s).round(), w, low - top);
                moving |= self.draw_lines(g, area, l, k * k, has && k > 0.95, dt);
            }
            _ => {}
        }
        let cover = between((cx - big / 2.0, p.1 + 4.0 * s, big, big), (left, p.1 + 6.0 * s, small, small), k);
        draw_art(g, m.art.as_ref(), cover, mix(18.0 * s, 12.0 * s, k), 1.0);
        if let Some(n) = note.as_ref().filter(|_| k < 0.5) {
            g.text(n, left, p.1 + 8.0 * s + big, w, 18.0 * s, 12.0 * s, false, 1, true, false, gray(1.0 - 2.0 * k));
        }
        let beside = left + small + 12.0 * s;
        // title and artist on the left, the lyrics switch on the right
        let (tx, ty, tw) = (mix(left, beside, k), mix(title_top, p.1 + 9.0 * s, k), mix(w, left + w - beside, k));
        g.text(&m.title, tx, ty, tw - 40.0 * s, 24.0 * s, 22.0 * s, true, 0, true, false, white(1.0));
        g.text(&m.artist, tx, ty + 25.0 * s, tw - 40.0 * s, 18.0 * s, 13.5 * s, true, 0, true, false, gray(1.0));
        self.lyrics_button(g, tx + tw - 16.0 * s, ty + 22.0 * s);

        self.scrubber(g, left, bottom - 166.0 * s, w);

        let y = bottom - 102.0 * s;
        self.star(g, cx - 150.0 * s, y, super::favorite(&m));
        let play = if m.playing { Glyph::Pause } else { Glyph::Play };
        for (dx, which, scale, act) in [(-80.0, Glyph::Backward, 1.15, Act::Prev), (0.0, play, 1.65, Act::Play), (80.0, Glyph::Forward, 1.15, Act::Next)] {
            let x = cx + dx * s;
            let r = around(x, y, 52.0 * s, 48.0 * s);
            if self.hot(r) {
                g.fill_circle(x, y, 23.0 * s, 0x24FFFFFF);
            }
            glyph(g, which, x, y, scale * s, 0xFFFFFFFF);
            self.hits.push((r, act));
        }
        self.volume(g, left, bottom - 62.0 * s, w);
        self.modes(g, cx, bottom - 24.0 * s);
        self.output_pill(g, cx, bottom - 24.0 * s);
        moving
    }

    fn draw_lines(&mut self, g: &mut Gfx, area: R, l: Arc<lyrics::Lyrics>, alpha: f32, live: bool, dt: f32) -> bool {
        let s = self.s;
        let (size, line_h) = (22.5 * s, (28.0 * s).ceil());
        let stale = self.measured.as_ref().map(|m| !Arc::ptr_eq(&m.of, &l) || m.width != area.2).unwrap_or(true);
        if stale {
            let wrapped: Vec<Vec<String>> = l.lines.iter().map(|x| wrap(g, shown(&x.text), area.2 - 2.0, size)).collect();
            let mut tops = vec![0.0f32];
            for w in &wrapped {
                tops.push(tops.last().unwrap() + w.len() as f32 * line_h + 14.0 * s);
            }
            let images = (0..wrapped.len()).map(|_| None).collect();
            self.measured = Some(Measured { of: l.clone(), width: area.2, wrapped, tops, images });
            // a new list starts at the song
            self.placed = false;
            self.hand_at = -100.0;
            self.fling = 0.0;
            self.held = false;
            self.dragging = false;
        }
        let Some(mut me) = self.measured.take() else { return false };
        let n = l.lines.len();
        let t = feed::timeline();
        let synced = if l.state == lyrics::Kind::Synced { t } else { None };
        let pos = synced.map(|t| t.now() + LEAD).unwrap_or(0.0);
        let at = synced.and_then(|_| l.line_at(pos));
        let mut follow = None;
        let mut line_moving = false;
        match synced {
            Some(t) if n > 0 => {
                // The sung line rests in the upper third.
                self.min = me.tops[0] - area.3 * 0.3;
                self.max = me.tops[n - 1] - area.3 * 0.3;
                follow = Some(me.tops[at.unwrap_or(0)] - area.3 * 0.3);
                // Frames start just before the next line is due, so its change is drawn from the beginning. The idle
                // timer is 200 ms, hence the margin.
                let next = at.map(|i| i + 1).unwrap_or(0);
                line_moving = t.playing && (at.map(|i| pos - l.lines[i].time < SLIDE).unwrap_or(false) || (next < n && l.lines[next].time - pos < 0.25));
            }
            _ => {
                self.min = 0.0;
                self.max = (me.tops[n] - area.3 + 8.0 * s).max(0.0);
            }
        }
        if !self.placed {
            self.placed = true;
            self.hand_target = self.min;
            self.snap(follow.unwrap_or(self.min));
        }
        let (offset, scrolling) = self.step_scroll(dt, follow);
        if live {
            self.area = Some(area);
        }
        g.clip(area.0 as i32, area.1 as i32, area.2.ceil() as i32, area.3.ceil() as i32);
        let fade = 28.0 * s;
        for i in 0..n {
            let (y, h) = (area.1 + me.tops[i] - offset, me.tops[i + 1] - me.tops[i]);
            if y + h < area.1 || y > area.1 + area.3 {
                continue;
            }
            // Faint towards the edges, except where the list starts or ends.
            let mid = y + h / 2.0;
            let mut edge = 1.0f32;
            if offset > self.min + 1.0 {
                edge = edge.min((mid - area.1) / fade);
            }
            if me.tops[n] - offset > area.3 + 1.0 {
                edge = edge.min((area.1 + area.3 - mid) / fade);
            }
            // 0 = resting, 1 = being sung; the change eases between the two.
            let mut lit = 0.0;
            if let Some(a) = at {
                if i == a || i + 1 == a {
                    let e = ease((pos - l.lines[a].time) / SLIDE) as f32;
                    lit = if i == a { e } else { 1.0 - e };
                }
            }
            let level = if synced.is_some() { DIM + (1.0 - DIM) * lit } else { 0.85 };
            let scale = if synced.is_some() { SMALL + (1.0 - SMALL) * lit } else { 1.0 };
            if me.images[i].is_none() {
                me.images[i] = text_image(&me.wrapped[i], area.2, line_h, size, false);
            }
            if let Some(img) = &me.images[i] {
                let (iw, ih) = (img.w as f32, img.h as f32);
                g.image(img, area.0, mid - (h / 2.0) * scale, iw * scale, ih * scale, alpha * level * edge.clamp(0.0, 1.0));
            }
            // Tap a line to jump to it.
            if live && synced.map(|t| t.can_seek).unwrap_or(false) && y >= area.1 && y + h <= area.1 + area.3 {
                self.hits.push(((area.0, y, area.2, h), Act::SeekTo(l.lines[i].time)));
            }
        }
        g.unclip();
        self.measured = Some(me);
        line_moving || scrolling
    }

    // A speech bubble with quote marks, struck through while lyrics are off.
    fn lyrics_button(&mut self, g: &mut Gfx, cx: f32, cy: f32) {
        let s = self.s;
        let on = super::lyrics_on();
        let r = around(cx, cy, 32.0 * s, 32.0 * s);
        let hover = self.hot(r);
        if on || hover {
            let a = if on { if hover { 0x42 } else { 0x2C } } else { 0x24 };
            g.fill_circle(cx, cy, 16.0 * s, argb(a, 255, 255, 255));
        }
        let c = if on { white(1.0) } else { gray(1.0) };
        let p = |x: f32, y: f32| (cx + x * s, cy + y * s);
        let pen = 1.8 * s;
        g.stroke_round(cx - 9.0 * s, cy - 8.0 * s, 18.0 * s, 13.5 * s, 4.0 * s, pen, c);
        g.polyline(&[p(-4.5, 5.5), p(-4.5, 9.0), p(-0.5, 5.5)], pen, c);
        for qx in [-3.4, 2.4] {
            g.fill_circle(cx + qx * s, cy - 2.0 * s, 1.8 * s, c);
            g.line(p(qx + 1.2, -1.6).0, p(qx + 1.2, -1.6).1, p(qx - 0.8, 1.6).0, p(qx - 0.8, 1.6).1, pen, c);
        }
        if !on {
            g.line(p(-9.5, -9.5).0, p(-9.5, -9.5).1, p(9.5, 9.5).0, p(9.5, 9.5).1, 4.0 * s, 0xFF000000);
            g.line(p(-10.0, -9.0).0, p(-10.0, -9.0).1, p(9.0, 10.0).0, p(9.0, 10.0).1, pen, c);
        }
        self.hits.push((r, Act::Lyrics));
    }

    // A capsule track with its knob.
    fn slider(&self, g: &mut Gfx, r: R, value: f32, knob: bool) {
        g.fill_round(r.0, r.1, r.2, r.3, r.3 / 2.0, 0x32FFFFFF);
        let w = r.2 * value.clamp(0.0, 1.0);
        if w >= r.3 {
            g.fill_round(r.0, r.1, w, r.3, r.3 / 2.0, 0xFFFFFFFF);
        }
        if knob {
            g.fill_circle(r.0 + w.max(r.3) - r.3 / 2.0, r.1 + r.3 / 2.0, r.3, 0xFFFFFFFF);
        }
    }

    fn scrubber(&mut self, g: &mut Gfx, left: f32, y: f32, w: f32) {
        let s = self.s;
        let Some(t) = feed::timeline().filter(|t| t.duration > 0.0) else { return };
        let pos = if matches!(self.drag, Drag::Scrub(_)) { self.scrub_at * t.duration } else { t.now() };
        self.slider(g, (left, y, w, 6.0 * s), (pos / t.duration) as f32, t.can_seek);
        g.text(&time_text(pos), left, y + 9.0 * s, 80.0 * s, 18.0 * s, 12.0 * s, false, 0, true, false, gray(1.0));
        g.text(&format!("-{}", time_text(t.duration - pos)), left + w - 80.0 * s, y + 9.0 * s, 80.0 * s, 18.0 * s, 12.0 * s, false, 2, true, false, gray(1.0));
        if t.can_seek {
            self.scrub_rect = Some((left, y - 10.0 * s, w, 26.0 * s));
        }
    }

    fn volume(&mut self, g: &mut Gfx, left: f32, y: f32, w: f32) {
        let s = self.s;
        let Some(v) = audio::volume() else { return };
        let cy = y + 3.0 * s;
        speaker(g, left + 8.0 * s, cy, 0.8 * s, false, gray(1.0));
        speaker(g, left + w - 8.0 * s, cy, 0.8 * s, true, gray(1.0));
        let r = (left + 28.0 * s, y, w - 60.0 * s, 6.0 * s);
        self.slider(g, r, v, true);
        self.volume_rect = Some((r.0, r.1 - 10.0 * s, r.2, r.3 + 20.0 * s));
    }

    fn star(&mut self, g: &mut Gfx, cx: f32, cy: f32, on: bool) {
        let s = self.s;
        let r = around(cx, cy, 40.0 * s, 40.0 * s);
        if self.hot(r) {
            g.fill_circle(cx, cy, 18.0 * s, 0x24FFFFFF);
        }
        let mut p: Vec<(f32, f32)> = (0..10)
            .map(|i| {
                let a = -std::f32::consts::FRAC_PI_2 + i as f32 * std::f32::consts::PI / 5.0;
                let radius = if i % 2 == 0 { 10.5 } else { 4.6 } * s;
                (cx + a.cos() * radius, cy + 0.8 * s + a.sin() * radius)
            })
            .collect();
        let c = if on { PINK } else { 0xFFFFFFFF };
        if on {
            g.fill_poly(&p, c);
        }
        p.push(p[0]);
        p.push(p[1]);
        g.polyline(&p, 1.8 * s, c);
        self.hits.push((r, Act::Star));
    }

    // Outside the transport buttons: shuffle on the left, repeat on the right, only when the player supports them.
    fn modes(&mut self, g: &mut Gfx, cx: f32, cy: f32) {
        let Some(m) = feed::modes() else { return };
        let s = self.s;
        if m.can_shuffle {
            self.mode_button(g, cx - 150.0 * s, cy, m.shuffle, false, false, Act::Shuffle);
        }
        if m.can_repeat {
            self.mode_button(g, cx + 150.0 * s, cy, m.repeat != 0, true, m.repeat == 1, Act::Repeat);
        }
    }

    #[allow(clippy::too_many_arguments)]
    fn mode_button(&mut self, g: &mut Gfx, cx: f32, cy: f32, on: bool, repeat: bool, one: bool, act: Act) {
        let s = self.s;
        let r = around(cx, cy, 40.0 * s, 40.0 * s);
        if on {
            g.fill_circle(cx, cy, 18.0 * s, with_alpha(PINK, if self.hot(r) { 0.35 } else { 0.22 }));
        } else if self.hot(r) {
            g.fill_circle(cx, cy, 18.0 * s, 0x24FFFFFF);
        }
        let c = if on { PINK } else { gray(1.0) };
        let p = |x: f32, y: f32| (cx + x * s, cy + y * s);
        let pen = 1.8 * s;
        if repeat {
            // two halves of a rounded loop, each ending in an arrow head
            g.arc(p(-5.0, -2.0).0, p(-5.0, -2.0).1, 4.0 * s, 180.0, 90.0, pen, c);
            g.polyline(&[p(-5.0, -6.0), p(7.0, -6.0)], pen, c);
            g.arc(p(5.0, 2.0).0, p(5.0, 2.0).1, 4.0 * s, 0.0, 90.0, pen, c);
            g.polyline(&[p(5.0, 6.0), p(-7.0, 6.0)], pen, c);
            g.polyline(&[p(4.5, -9.0), p(7.5, -6.0), p(4.5, -3.0)], pen, c);
            g.polyline(&[p(-4.5, 3.0), p(-7.5, 6.0), p(-4.5, 9.0)], pen, c);
        } else {
            g.bezier([p(-9.0, -5.0), p(-1.0, -5.0), p(0.0, 5.0), p(8.0, 5.0)], pen, c);
            g.bezier([p(-9.0, 5.0), p(-1.0, 5.0), p(0.0, -5.0), p(8.0, -5.0)], pen, c);
            g.polyline(&[p(5.5, -8.0), p(8.5, -5.0), p(5.5, -2.0)], pen, c);
            g.polyline(&[p(5.5, 2.0), p(8.5, 5.0), p(5.5, 8.0)], pen, c);
        }
        if one {
            let (bx, by) = p(9.0, -9.0);
            g.fill_circle(bx, by, 6.0 * s, PINK);
            g.polyline(&[(bx - 1.6 * s, by - 1.4 * s), (bx + 0.4 * s, by - 3.0 * s), (bx + 0.4 * s, by + 3.0 * s)], 1.4 * s, 0xFFFFFFFF);
        }
        self.hits.push((r, act));
    }

    // The current output device; a tap lists the others.
    fn output_pill(&mut self, g: &mut Gfx, cx: f32, cy: f32) {
        let s = self.s;
        let Some(o) = audio::outputs().filter(|o| !o.all.is_empty()) else { return };
        let name = o.all.iter().find(|d| d.0 == o.default).map(|d| d.1.as_str()).unwrap_or("Sound output");
        let tw = (150.0 * s).min(g.measure(name, 12.0 * s, false) + 2.0);
        let pw = tw + 46.0 * s;
        let r = (cx - pw / 2.0, cy - 15.0 * s, pw, 30.0 * s);
        g.fill_round(r.0, r.1, r.2, r.3, r.3 / 2.0, if self.hot(r) { 0x42FFFFFF } else { 0x24FFFFFF });
        speaker(g, r.0 + 20.0 * s, cy, 0.75 * s, true, 0xFFFFFFFF);
        g.text(name, r.0 + 33.0 * s, r.1, tw + 4.0 * s, r.3, 12.0 * s, false, 0, true, false, 0xFFFFFFFF);
        self.hits.push((r, Act::Outputs));
    }

    fn draw_outputs(&mut self, g: &mut Gfx, p: R) {
        let s = self.s;
        audio::refresh_outputs(false);
        let Some(o) = audio::outputs() else { return };
        let (left, w, row) = (p.0 + INSET * s, p.2 - 2.0 * INSET * s, 44.0 * s);
        let top = p.1 + 6.0 * s;
        let over = (o.all.len() + 1) as f32 * (row + 6.0 * s) - (p.3 - 12.0 * s);
        self.list_scroll = self.list_scroll.min(over).max(0.0);
        let mut y = top - self.list_scroll;
        let low = p.1 + p.3;
        g.clip(left as i32, top as i32, w.ceil() as i32, (low - top - 4.0 * s) as i32);
        for (id, name) in &o.all {
            let r = (left, y, w, row);
            let visible = y >= top - 1.0 && y + row <= low;
            g.fill_round(r.0, r.1, r.2, r.3, (RADIUS - INSET) * s / 1.6, if self.hot(r) { 0x2CFFFFFF } else { 0x16FFFFFF });
            if visible {
                g.text(name, left + 14.0 * s, y, w - 52.0 * s, row, 13.5 * s, true, 0, true, false, 0xFFFFFFFF);
                self.hits.push((r, Act::Choose(id.clone())));
            }
            if *id == o.default {
                let (x, cy) = (left + w - 22.0 * s, y + row / 2.0);
                g.polyline(&[(x - 6.0 * s, cy), (x - 2.0 * s, cy + 4.5 * s), (x + 6.0 * s, cy - 5.0 * s)], 2.2 * s, PINK);
            }
            y += row + 6.0 * s;
        }
        if y >= top - 1.0 && y + row <= low {
            g.text("Sound settings\u{2026}", left, y, w, row, 12.0 * s, false, 1, true, false, gray(1.0));
            self.hits.push(((left, y, w, row), Act::SoundSettings));
        }
        g.unclip();
    }
}

fn speaker(g: &mut Gfx, cx: f32, cy: f32, k: f32, waves: bool, c: u32) {
    let p = |x: f32, y: f32| (cx + x * k, cy + y * k);
    g.fill_poly(&[p(-7.0, -3.0), p(-4.0, -3.0), p(1.0, -8.0), p(1.0, 8.0), p(-4.0, 3.0), p(-7.0, 3.0)], c);
    if waves {
        for radius in [4.5, 8.5] {
            g.arc(p(1.0, 0.0).0, cy, radius * k, -45.0, 90.0, 1.6 * k, c);
        }
    }
}
