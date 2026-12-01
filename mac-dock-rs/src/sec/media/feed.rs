//! The Windows media session (SMTC) on one worker thread: track, cover, timeline, shuffle/repeat and commands.
//! Port of C# MediaFeed (Notifications.cs, IslandMedia.cs, IslandMediaHold.cs, IslandShuffle.cs).
use std::sync::mpsc::{channel, RecvTimeoutError, Sender};
use std::sync::{Arc, Mutex, OnceLock};
use std::time::{Duration, Instant, SystemTime, UNIX_EPOCH};
use windows::Graphics::Imaging::*;
use windows::Media::Control::*;
use windows::Media::MediaPlaybackAutoRepeatMode;
use windows::Storage::Streams::IRandomAccessStream;
use windows_core::Interface;

type Session = GlobalSystemMediaTransportControlsSession;

/// SMTC cover, premultiplied BGRA.
pub struct Art {
    pub w: i32,
    pub h: i32,
    pub bgra: Vec<u8>,
    /// 0xFFRRGGBB taken from the cover for the visualizer and tints, as on iOS.
    pub tint: u32,
}

#[derive(Clone)]
pub struct Info {
    pub title: String,
    pub artist: String,
    pub album: String,
    pub playing: bool,
    pub art: Option<Arc<Art>>,
}

#[derive(Clone, Copy)]
pub struct Timeline {
    pub position: f64,
    pub duration: f64,
    pub start: f64,
    pub at: Instant,
    pub stamp: u64, // FILETIME of the report
    pub playing: bool,
    pub can_seek: bool,
}
impl Timeline {
    pub fn now(&self) -> f64 {
        let p = self.position + if self.playing { self.at.elapsed().as_secs_f64() } else { 0.0 };
        p.min(self.duration).max(0.0)
    }
}

/// repeat: 0 off, 1 this track, 2 the whole list.
#[derive(Clone, Copy, PartialEq)]
pub struct Modes {
    pub can_shuffle: bool,
    pub can_repeat: bool,
    pub shuffle: bool,
    pub repeat: i32,
}

#[derive(Default)]
struct State {
    info: Option<Info>,
    timeline: Option<Timeline>,
    modes: Option<Modes>,
    seeked: Option<Timeline>, // shown until the app reports a position newer than our seek
    asked: Option<(Modes, Instant)>,
}

#[derive(Clone, Copy)]
enum Cmd {
    Toggle,
    Next,
    Prev,
    Seek(i64),
    Shuffle(bool),
    Repeat(i32),
    Wake,
}

static STATE: Mutex<Option<State>> = Mutex::new(None);
static TX: OnceLock<Sender<Cmd>> = OnceLock::new();

fn with<T>(f: impl FnOnce(&mut State) -> T) -> T {
    let mut g = STATE.lock().unwrap_or_else(|e| e.into_inner());
    f(g.get_or_insert_with(State::default))
}

pub fn info() -> Option<Info> {
    with(|s| s.info.clone())
}
pub fn timeline() -> Option<Timeline> {
    with(|s| s.timeline)
}
pub fn modes() -> Option<Modes> {
    with(|s| s.modes)
}

fn send(c: Cmd) {
    if let Some(t) = TX.get() {
        let _ = t.send(c);
    }
}
pub fn toggle_play_pause() {
    send(Cmd::Toggle);
}
pub fn next() {
    send(Cmd::Next);
}
pub fn previous() {
    send(Cmd::Prev);
}
pub fn wake() {
    send(Cmd::Wake);
}

pub fn seek(seconds: f64) {
    let ticks = with(|s| {
        let mut t = s.timeline?;
        t.position = seconds.max(0.0).min(t.duration);
        t.at = Instant::now();
        t.stamp = filetime_now();
        s.timeline = Some(t);
        s.seeked = Some(t);
        Some(((t.start + t.position) * 1e7) as i64)
    });
    if let Some(k) = ticks {
        send(Cmd::Seek(k));
    }
}

fn ask(change: impl FnOnce(Modes) -> Option<(Modes, Cmd)>) {
    let cmd = with(|s| {
        let (m, c) = change(s.modes?)?;
        s.modes = Some(m);
        s.asked = Some((m, Instant::now()));
        Some(c)
    });
    if let Some(c) = cmd {
        send(c);
    }
}
pub fn toggle_shuffle() {
    ask(|mut m| {
        if !m.can_shuffle {
            return None;
        }
        m.shuffle = !m.shuffle;
        Some((m, Cmd::Shuffle(m.shuffle)))
    });
}
/// off, all, one.
pub fn cycle_repeat() {
    ask(|mut m| {
        if !m.can_repeat {
            return None;
        }
        m.repeat = match m.repeat {
            0 => 2,
            2 => 1,
            _ => 0,
        };
        Some((m, Cmd::Repeat(m.repeat)))
    });
}

fn filetime_now() -> u64 {
    SystemTime::now().duration_since(UNIX_EPOCH).map(|d| (d.as_nanos() / 100) as u64).unwrap_or(0) + 116_444_736_000_000_000
}

/// Starts the worker once. `enabled` is polled so a switched-off Now Playing costs nothing.
pub fn start(enabled: fn() -> bool) {
    let (tx, rx) = channel::<Cmd>();
    if TX.set(tx).is_err() {
        return;
    }
    std::thread::spawn(move || {
        unsafe {
            let _ = windows::Win32::System::Com::CoInitializeEx(None, windows::Win32::System::Com::COINIT_MULTITHREADED);
        }
        let mut w = Worker::default();
        loop {
            if enabled() {
                w.poll();
            } else {
                with(|s| *s = State::default());
                w = Worker::default();
            }
            match rx.recv_timeout(Duration::from_millis(if enabled() { 800 } else { 5000 })) {
                Ok(c) => {
                    w.run(c);
                    while let Ok(c) = rx.try_recv() {
                        w.run(c);
                    }
                    if !matches!(c, Cmd::Wake) {
                        std::thread::sleep(Duration::from_millis(120)); // let the player act before re-reading
                    }
                }
                Err(RecvTimeoutError::Timeout) => {}
                Err(_) => return,
            }
        }
    });
}

const HOLD: f64 = 6.0;

#[derive(Default)]
struct Worker {
    manager: Option<GlobalSystemMediaTransportControlsSessionManager>,
    session: Option<Session>,
    art_key: String,
    art_polls: u32,
    art_fresh: bool,
    art: Option<Arc<Art>>,
    held_at: Option<Instant>,
    held_timeline: Option<Timeline>,
    timeline_at: Option<Instant>,
}

impl Worker {
    fn run(&mut self, c: Cmd) {
        let Some(s) = &self.session else { return };
        let r = match c {
            Cmd::Toggle => s.TryTogglePlayPauseAsync().and_then(|o| o.join()),
            Cmd::Next => s.TrySkipNextAsync().and_then(|o| o.join()),
            Cmd::Prev => s.TrySkipPreviousAsync().and_then(|o| o.join()),
            Cmd::Seek(t) => s.TryChangePlaybackPositionAsync(t).and_then(|o| o.join()),
            Cmd::Shuffle(on) => s.TryChangeShuffleActiveAsync(on).and_then(|o| o.join()),
            Cmd::Repeat(m) => s.TryChangeAutoRepeatModeAsync(MediaPlaybackAutoRepeatMode(m)).and_then(|o| o.join()),
            Cmd::Wake => return,
        };
        if let Err(e) = r {
            crate::util::log(&format!("Media command: {:?}", e));
        }
    }

    // A player switching tracks briefly reports nothing: the last track (and card height) is held for a few seconds.
    fn poll(&mut self) {
        match self.read() {
            None => {
                let holding = self.held_at.map(|t| t.elapsed().as_secs_f64() < HOLD).unwrap_or(false);
                let held = self.held_timeline;
                with(|s| {
                    if holding {
                        s.timeline = held;
                    } else {
                        s.info = None;
                        s.timeline = None;
                        s.modes = None;
                    }
                });
            }
            Some((info, mut timeline, modes)) => {
                self.held_at = Some(Instant::now());
                if let Some(t) = timeline {
                    self.held_timeline = Some(t);
                    self.timeline_at = Some(Instant::now());
                } else if self.held_timeline.is_some() && self.timeline_at.map(|t| t.elapsed().as_secs_f64() < HOLD).unwrap_or(false) {
                    timeline = self.held_timeline;
                } else {
                    self.held_timeline = None;
                }
                with(|s| {
                    if let (Some(t), Some(k)) = (timeline.as_mut(), s.seeked) {
                        if t.stamp < k.stamp && k.at.elapsed().as_secs() < 8 {
                            t.position = k.position;
                            t.at = k.at;
                            t.stamp = t.stamp.min(k.stamp);
                        }
                    }
                    s.info = Some(info);
                    s.timeline = timeline;
                    match (modes, s.asked) {
                        (Some(m), Some((want, at))) if at.elapsed().as_secs() < 3 && (want.shuffle != m.shuffle || want.repeat != m.repeat) => {}
                        _ => {
                            s.asked = None;
                            s.modes = modes;
                        }
                    }
                });
            }
        }
    }

    fn read(&mut self) -> Option<(Info, Option<Timeline>, Option<Modes>)> {
        if self.manager.is_none() {
            self.manager = GlobalSystemMediaTransportControlsSessionManager::RequestAsync().ok().and_then(|o| o.join().ok());
        }
        let s = match self.manager.as_ref()?.GetCurrentSession() {
            Ok(s) => s,
            Err(_) => {
                self.session = None;
                return None;
            }
        };
        self.session = Some(s.clone());
        let p = s.TryGetMediaPropertiesAsync().and_then(|o| o.join()).ok()?;
        let title = p.Title().map(|t| t.to_string()).unwrap_or_default();
        if title.is_empty() {
            return None;
        }
        let artist = p.Artist().map(|t| t.to_string()).unwrap_or_default();
        let album = p.AlbumTitle().map(|t| t.to_string()).unwrap_or_default();
        // The old cover stays until the new one is there; a track that has none loses it after a few polls.
        let key = format!("{}\n{}", title, artist);
        if key != self.art_key {
            self.art_key = key;
            self.art_polls = 0;
            let cover = load_art(&p);
            self.art_fresh = cover.is_some();
            if cover.is_some() {
                self.art = cover;
            }
        } else {
            self.art_polls = self.art_polls.saturating_add(1);
            if self.art_polls == 2 || self.art_polls == 6 {
                let cover = load_art(&p); // thumbnails often arrive after the title
                if cover.is_some() {
                    self.art_fresh = true;
                    self.art = cover;
                } else if self.art_polls == 6 && !self.art_fresh {
                    self.art = None;
                }
            }
        }
        let pi = s.GetPlaybackInfo().ok();
        let playing = pi.as_ref().and_then(|i| i.PlaybackStatus().ok()) == Some(GlobalSystemMediaTransportControlsSessionPlaybackStatus::Playing);
        let timeline = read_timeline(&s, playing);
        let modes = pi.as_ref().and_then(|i| {
            let c = i.Controls().ok()?;
            Some(Modes {
                can_shuffle: c.IsShuffleEnabled().ok()?,
                can_repeat: c.IsRepeatEnabled().ok()?,
                shuffle: i.IsShuffleActive().ok().and_then(|r| r.Value().ok()).unwrap_or(false),
                repeat: i.AutoRepeatMode().ok().and_then(|r| r.Value().ok()).map(|m| m.0).unwrap_or(0),
            })
        });
        Some((Info { title, artist, album, playing, art: self.art.clone() }, timeline, modes))
    }
}

fn read_timeline(s: &Session, playing: bool) -> Option<Timeline> {
    let t = s.GetTimelineProperties().ok()?;
    let start = t.StartTime().ok()?.Duration as f64 / 1e7;
    let end = t.EndTime().ok()?.Duration as f64 / 1e7;
    let pos = t.Position().ok()?.Duration as f64 / 1e7;
    let duration = end - start;
    if duration < 1.0 {
        return None; // live streams and apps that report no timeline
    }
    let can_seek = s.GetPlaybackInfo().and_then(|i| i.Controls()).and_then(|c| c.IsPlaybackPositionEnabled()).unwrap_or(false);
    let now = filetime_now();
    let mut stamp = t.LastUpdatedTime().ok()?.UniversalTime.max(0) as u64;
    if stamp < 125_911_584_000_000_000 || stamp > now {
        stamp = now; // before 2000 or in the future
    }
    let at = Instant::now().checked_sub(Duration::from_nanos((now - stamp).saturating_mul(100))).unwrap_or_else(Instant::now);
    Some(Timeline { position: pos - start, duration, start, at, stamp, playing, can_seek })
}

fn load_art(p: &GlobalSystemMediaTransportControlsSessionMediaProperties) -> Option<Arc<Art>> {
    let run = || -> windows_core::Result<Art> {
        let stream: IRandomAccessStream = p.Thumbnail()?.OpenReadAsync()?.join()?.cast()?;
        let dec = BitmapDecoder::CreateAsync(&stream)?.join()?;
        let (sw, sh) = (dec.PixelWidth()?.max(1), dec.PixelHeight()?.max(1));
        let k = (512.0 / sw.max(sh) as f64).min(1.0);
        let (w, h) = (((sw as f64 * k) as u32).max(1), ((sh as f64 * k) as u32).max(1));
        let tf = BitmapTransform::new()?;
        tf.SetScaledWidth(w)?;
        tf.SetScaledHeight(h)?;
        tf.SetInterpolationMode(BitmapInterpolationMode::Fant)?;
        let data = dec
            .GetPixelDataTransformedAsync(BitmapPixelFormat::Bgra8, BitmapAlphaMode::Premultiplied, &tf, ExifOrientationMode::IgnoreExifOrientation, ColorManagementMode::DoNotColorManage)?
            .join()?;
        let bgra = data.DetachPixelData()?.to_vec();
        let tint = tint_of(w as usize, h as usize, &bgra);
        Ok(Art { w: w as i32, h: h as i32, bgra, tint })
    };
    run().ok().filter(|a| a.bgra.len() >= (a.w * a.h * 4) as usize).map(Arc::new)
}

// Average of an 8x8 sample weighted by saturation x brightness, lifted to a bright shade.
fn tint_of(w: usize, h: usize, px: &[u8]) -> u32 {
    let (mut r, mut g, mut b, mut sum) = (0.0f64, 0.0, 0.0, 0.0);
    for y in 0..8 {
        for x in 0..8 {
            let o = ((y * 2 + 1) * h / 16 * w + (x * 2 + 1) * w / 16) * 4;
            if o + 2 >= px.len() {
                continue;
            }
            let (cb, cg, cr) = (px[o] as f64, px[o + 1] as f64, px[o + 2] as f64);
            let (hi, lo) = (cr.max(cg).max(cb), cr.min(cg).min(cb));
            let light = (hi + lo) / 510.0;
            let sat = if hi == lo { 0.0 } else { (hi - lo) / if light <= 0.5 { hi + lo } else { 510.0 - hi - lo } };
            let k = 0.05 + sat * light;
            r += cr * k;
            g += cg * k;
            b += cb * k;
            sum += k;
        }
    }
    if sum <= 0.0 {
        return 0xFFFF_FFFF;
    }
    let (r, g, b) = (r / sum, g / sum, b / sum);
    let lift = 245.0 / r.max(g).max(b).max(1.0);
    let c = |v: f64| (v * lift).min(255.0) as u32;
    0xFF00_0000 | (c(r) << 16) | (c(g) << 8) | c(b)
}
