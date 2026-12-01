//! Section "capture" of the C# parity port (see PARITY-GAPS.md). Owned by one thread: only that thread edits this file
//! and files under src/sec/capture/. Hooks are called from src/ext.rs; keep their signatures.
//! Screenshots, recording, popup, Quick Note and reminders, file shelf, drop actions, downloads, recent screenshots,
//! image and PDF tools. Shared-file hooks still wanted: scratch/hook-requests-capture.md.
#![allow(dead_code)] // part of the public surface is waiting for those hooks
mod cards;
mod files;
mod flate;
pub mod imaging;
mod notes;
mod pdf;
mod picker;
mod popup;
pub mod shot;
mod util;

use crate::ext::*;
use crate::gfx::*;
pub use notes::add as add_note;
pub use shot::{countdown_left, recording, ShotKind};
use std::cell::RefCell;
use std::collections::HashMap;
use std::path::PathBuf;
use std::sync::atomic::{AtomicU32, Ordering};
use std::sync::Arc;
use std::time::Instant;
use util::{Ev, Kind};
use windows::Win32::Foundation::*;
use windows::Win32::UI::Input::KeyboardAndMouse::*;
use windows::Win32::UI::WindowsAndMessaging::*;

pub(crate) const ID_POPUP: isize = ID_CAPTURE + 1;
pub(crate) const ID_TOAST: isize = ID_CAPTURE + 2;
pub(crate) const ID_PICKER: isize = ID_CAPTURE + 3;
pub(crate) const ID_EDITOR: isize = ID_CAPTURE + 4;
const T_TICK: usize = 1301;
const T_AFTER: usize = 1302;
const T_LIVE: usize = 1303;
const HK_NOTE: i32 = 0x5C01;
const NOTE_KEY: &str = "Ctrl+Alt+N";

#[derive(Clone)]
pub(crate) struct Preview {
    image: Arc<shot::Pic>,
    path: Option<PathBuf>,
    fresh: bool,
}

#[derive(Default)]
struct State {
    preview: Option<(shot::Shot, Instant, bool)>,
    after: Vec<Box<dyn FnOnce()>>,
    note_key: String,
    strip: HashMap<String, Pixels>,
    show_card: Option<fn(&str)>,
    was_recording: bool,
}
thread_local! { static ST: RefCell<State> = RefCell::new(State::default()); }
static THUMBS: AtomicU32 = AtomicU32::new(0);

pub(crate) fn msg() -> HWND {
    HWND(util::MSG.load(Ordering::Relaxed) as *mut _)
}
pub(crate) fn toast(text: &str) {
    util::post(Ev::Toast(text.into())); // safe from any thread
}
/// Result pop-up on the island (0 good, 1 warn, 2 bad), or the top-centre label when the island is off.
pub(crate) fn pop(text: &str, sub: &str, kind: u8) {
    util::post(Ev::Pop(text.into(), sub.into(), kind));
}
/// Cards are cached by the stack: ask for a repaint (from the message loop, never from inside a stack call).
pub(crate) fn redraw_island() {
    util::post(Ev::Redraw);
}
fn repaint() {
    let i = &mut crate::app().island;
    i.stack.invalidate();
    i.dirty();
    i.kick_pub();
}

fn close_panel() {
    let i = &mut crate::app().island;
    if i.mode == crate::island::Mode::Center {
        i.stack.close();
        i.mode = crate::island::Mode::Idle;
        i.kick_pub();
    }
}
/// Closes the island first, so a capture shows the desktop and not the open panel.
pub(crate) fn after_close(what: Box<dyn FnOnce()>) {
    ST.with(|s| s.borrow_mut().after.push(what));
    redraw_island(); // the message loop closes the panel
    unsafe {
        SetTimer(Some(msg()), T_AFTER, 600, None);
    }
}

fn island_note(text: &str, sub: &str, color: u32, seconds: f32) -> bool {
    let a = crate::app();
    if !a.cfg.s.island_on || a.fullscreen {
        return false;
    }
    close_panel();
    a.island.show_toast(text, sub, color, 0, -1.0, seconds, "", None);
    true
}

// ---------- finished captures ----------

fn on_shot(s: shot::Shot) {
    let island = util::on("island-screenshot", true) && crate::app().cfg.s.island_on;
    let show = ST.with(|st| {
        let mut st = st.borrow_mut();
        st.preview = island.then(|| (s.clone(), Instant::now(), true));
        st.show_card
    });
    repaint();
    match show {
        Some(f) if island => f("screenshot"),
        // opening the stack on the preview needs a hook: until then the corner popup shows it
        _ => popup::show_shot(s),
    }
}
/// The island card's preview, for 60 s after a shot.
pub(crate) fn preview() -> Option<Preview> {
    ST.with(|s| {
        s.borrow().preview.as_ref().filter(|p| p.1.elapsed().as_secs() < 60).map(|p| Preview { image: p.0.image.clone(), path: p.0.path.as_ref().map(|x| x.lock().unwrap().clone()), fresh: p.2 })
    })
}
pub(crate) fn preview_path() -> Option<PathBuf> {
    preview().and_then(|p| p.path)
}
pub(crate) fn preview_drawn() {
    ST.with(|s| {
        if let Some(p) = s.borrow_mut().preview.as_mut() {
            p.2 = false;
        }
    })
}
pub(crate) fn clear_preview() {
    ST.with(|s| s.borrow_mut().preview = None);
    redraw_island();
}
/// The file behind the preview; a clipboard-only shot is written to the scratch folder only when opened or dragged.
fn preview_file() -> Option<PathBuf> {
    let p = preview()?;
    if let Some(path) = p.path {
        shot::wait_saved(&path);
        return preview_path().filter(|p| p.exists());
    }
    let f = popup::write_scratch(&p.image)?;
    ST.with(|s| {
        if let Some(p) = s.borrow_mut().preview.as_mut() {
            p.0.path = Some(Arc::new(std::sync::Mutex::new(f.clone())));
        }
    });
    Some(f)
}
pub(crate) fn preview_action(a: popup::Action) {
    let Some(f) = preview_file() else { return };
    if popup::run(a, &f) {
        if a == popup::Action::Delete {
            clear_preview();
        } else if a != popup::Action::Copy {
            after_close(Box::new(|| {})); // not from inside the stack's own call
        }
    }
    redraw_island();
}

pub(crate) fn strip_thumb(path: &str) -> Option<Pixels> {
    ST.with(|s| s.borrow().strip.get(path).map(|p| Pixels { w: p.w, h: p.h, bgra: p.bgra.clone() }))
}
pub(crate) fn thumb_version() -> u32 {
    THUMBS.load(Ordering::Relaxed)
}

pub(crate) fn sync_recording() {
    let on = shot::recording();
    let changed = ST.with(|s| {
        let mut s = s.borrow_mut();
        let c = s.was_recording != on;
        s.was_recording = on;
        c
    });
    if changed {
        repaint();
    }
}

// ---------- public surface for the other sections (see the hook requests) ----------

/// Menu bar and Control Center button: the whole desktop.
pub fn screenshot() {
    shot::take(ShotKind::Full, 0, true);
}
pub fn toggle_record() {
    shot::toggle_record();
}
fn capture_button(key: &str) -> bool {
    util::on(key, util::on("capture-buttons", true))
}
pub fn bar_shot() -> bool {
    capture_button("capture-bar-shot")
}
pub fn bar_rec() -> bool {
    capture_button("capture-bar-rec")
}
pub fn tile_shot() -> bool {
    capture_button("capture-tile-shot")
}
pub fn tile_rec() -> bool {
    capture_button("capture-tile-rec")
}
/// Lets a screenshot open the Smart Stack on its preview card.
pub fn set_show_card(f: fn(&str)) {
    ST.with(|s| s.borrow_mut().show_card = Some(f));
}
/// True while the idle pill should show the countdown or the recording timer.
pub fn pill_active() -> bool {
    util::on("island-capture", true) && (shot::recording() || shot::countdown_left() > 0)
}
/// Compact pill while recording: pulsing red dot and the elapsed time. False when there is nothing to show.
pub fn draw_idle_pill(g: &mut Gfx, r: (f32, f32, f32, f32), alpha: f32) -> bool {
    if !pill_active() {
        return false;
    }
    let s = r.3 / 28.0;
    let cy = r.1 + r.3 / 2.0;
    let left = shot::countdown_left();
    let (text, color) = if left > 0 {
        (format!("{} s", left), argb(255, 255, 214, 10))
    } else {
        let t = shot::rec_seconds();
        (format!("{}:{:02}", t / 60, t % 60), argb(255, 255, 69, 58))
    };
    let tick = unsafe { windows::Win32::System::SystemInformation::GetTickCount64() };
    let pulse = if left > 0 { 1.0 } else { 0.7 + 0.3 * (tick as f64 / 300.0).sin() as f32 };
    g.fill_circle(r.0 + 14.5 * s, cy, 4.5 * s, with_alpha(color, alpha * pulse));
    g.text(&text, r.0 + 22.0 * s, r.1, r.2 - 33.0 * s, r.3, 12.0 * s, true, 2, true, false, with_alpha(color, alpha));
    true
}
pub fn shelf_count() -> usize {
    files::count()
}
/// Files are being dragged over the island. False when nothing here takes them.
pub fn drag_enter(list: Vec<String>) -> bool {
    let wanted = !files::DRAGGING.load(Ordering::Relaxed) && !list.is_empty() && (util::on("island-shelf", true) || !files::actions_for(&list).is_empty());
    if wanted {
        files::SHELF.with(|s| s.borrow_mut().drag = Some(list));
        redraw_island();
    }
    wanted
}
/// `x`, `y` and the tile size `w` x `h` in the shelf card's own coordinates, `s` its scale.
pub fn drag_over(x: f32, y: f32, w: f32, h: f32, s: f32) {
    let changed = files::SHELF.with(|sh| {
        let mut sh = sh.borrow_mut();
        let Some(d) = sh.drag.clone() else { return false };
        let ids = files::actions_for(&d);
        let over = ids.iter().enumerate().find(|(slot, _)| {
            let t = cards::action_rect((0.0, 0.0, w, h), s, *slot, ids.len());
            x >= t.0 && x < t.0 + t.2 && y >= t.1 && y < t.1 + t.3
        });
        let over = over.map(|o| *o.1);
        let c = over != sh.over;
        sh.over = over;
        c
    });
    if changed {
        redraw_island();
    }
}
pub fn drag_leave() {
    files::SHELF.with(|s| {
        let mut s = s.borrow_mut();
        s.drag = None;
        s.over = None;
    });
    redraw_island();
}
/// A drop: on an action tile it runs that action, anywhere else the files go to the shelf.
pub fn drop_files(list: Vec<String>) -> bool {
    let tile = files::SHELF.with(|s| s.borrow().over);
    drag_leave();
    match tile {
        // run after the drop returns, so the source app is not kept waiting
        Some(a) => after_close(Box::new(move || files::run_action(a, list))),
        None if util::on("island-shelf", true) => files::add(&list),
        None => return false,
    }
    true
}
/// A drag that started inside one of our cards at (x, y) of a `w` wide tile.
pub fn card_drag(card: &str, x: f32, _y: f32, w: f32) -> bool {
    let col = |n: usize| ((x / w.max(1.0)) * n as f32).max(0.0) as usize;
    match card {
        "screenshot" => preview_file().map(|f| util::drag_out(msg(), &[f.to_string_lossy().into_owned()])).unwrap_or(false),
        "shotstrip" => {
            let f = files::STRIP.lock().unwrap().get(col(4)).map(|f| f.0.clone());
            f.map(|f| files::drag(Some(&f.to_string_lossy()))).unwrap_or(false)
        }
        "shelf" => {
            let p = files::SHELF.with(|s| {
                let s = s.borrow();
                s.items.get(s.scroll.min(s.items.len()) * 5 + col(5)).map(|i| i.path.clone())
            });
            files::drag(p.as_deref())
        }
        _ => false,
    }
}
pub fn card_wheel(card: &str, delta: i32) -> bool {
    if card != "shelf" || files::count() <= 5 {
        return false;
    }
    files::SHELF.with(|s| {
        let mut s = s.borrow_mut();
        s.scroll = if delta < 0 { s.scroll.saturating_add(1) } else { s.scroll.saturating_sub(1) };
    });
    redraw_island();
    true
}

// ---------- section hooks ----------

fn sync_watch() {
    let a = crate::app();
    let mut c = files::CFG.lock().unwrap();
    c.downloads_on = a.cfg.s.island_on && util::on("island-downloads", true) && !a.test;
    c.strip_on = a.cfg.s.island_on && util::on("island-shotstrip", true);
    c.strip_dirs = vec![Kind::Shots.current(), Kind::Shots.default(), util::pictures().join("MacDock Captures")];
}

fn parse_hotkey(text: &str) -> Option<(HOT_KEY_MODIFIERS, u32)> {
    let mut mods = MOD_NOREPEAT;
    let mut vk = None;
    for p in text.split('+').map(str::trim) {
        match p.to_ascii_lowercase().as_str() {
            "ctrl" => mods |= MOD_CONTROL,
            "alt" => mods |= MOD_ALT,
            "shift" => mods |= MOD_SHIFT,
            "win" => mods |= MOD_WIN,
            k if k.len() == 1 && k.chars().all(|c| c.is_ascii_alphanumeric()) => vk = Some(k.to_ascii_uppercase().as_bytes()[0] as u32),
            _ => return None,
        }
    }
    vk.map(|v| (mods, v))
}
fn register_hotkey() {
    let want = if util::on("island-notes", true) { util::os("hotkey-island-note", NOTE_KEY) } else { "off".into() };
    if ST.with(|s| s.borrow().note_key == want) {
        return;
    }
    ST.with(|s| s.borrow_mut().note_key = want.clone());
    unsafe {
        let _ = UnregisterHotKey(Some(msg()), HK_NOTE);
        if let Some((m, k)) = parse_hotkey(&want) {
            if RegisterHotKey(Some(msg()), HK_NOTE, m, k).is_err() {
                crate::util::log(&format!("Island shortcut {} is taken by another app", want));
            }
        }
    }
}

/// Called once after the dock is shown (UI thread). Start workers here.
pub fn start() {
    let h = crate::win::create(ID_CAPTURE, false, false, true, false, 0, 0, 1, 1);
    util::MSG.store(h.0 as isize, Ordering::Relaxed);
    sync_watch();
    files::start_watcher();
    // image tools are off by default: keep their tiles out until switched on
    for k in [cards::Kind::Reduce, cards::Kind::Convert] {
        if !util::on(k.gate().0, false) && crate::sec::stack::layout::shown(k.id()) {
            crate::sec::stack::layout::set_shown(k.id(), false);
            crate::app().cfg.reload();
        }
    }
    register_hotkey();
    unsafe {
        SetTimer(Some(h), T_TICK, 1000, None);
    }
}

/// Row labels must be 'static: each distinct text is kept once.
fn keep(s: String) -> &'static str {
    static SEEN: std::sync::Mutex<Vec<&'static str>> = std::sync::Mutex::new(Vec::new());
    let mut v = SEEN.lock().unwrap();
    if let Some(x) = v.iter().find(|x| **x == s) {
        return x;
    }
    let x: &'static str = Box::leak(s.into_boxed_str());
    v.push(x);
    x
}

/// Settings rows this section adds to Settings page `page` (0 General, 1 Dock, 2 Menu Bar, 3 Island, 4 Appearance).
pub fn settings_rows(page: u32) -> Vec<Row> {
    let toggle = |label, sub, key, def| Row::Toggle { label, sub, key, def };
    let btn = |label, id| Row::Button { label, id };
    match page {
        0 => {
            let ff = shot::find_ffmpeg().is_some();
            vec![
                Row::Header("Screenshots"),
                toggle("Save screenshots to a file", "Off copies to the clipboard only", "capture-save", true),
                Row::Pick { label: "Screenshot delay", key: "capture-delay" },
                toggle("Adjust the area before capturing", "Keep the box to move or resize, then Return", "capture-adjust", false),
                btn(keep(format!("Screenshots folder: {}  (choose…)", util::short(&Kind::Shots.current().to_string_lossy()))), "cap-shots-choose"),
                btn("Open screenshots folder", "cap-shots-open"),
                btn("Reset screenshots folder to default", "cap-shots-reset"),
                Row::Header(if ff { "Screen recording (ffmpeg found)" } else { "Screen recording (Xbox Game Bar: saves to Videos\\Captures)" }),
                btn(keep(format!("Recordings folder: {}  (choose…)", util::short(&Kind::Records.current().to_string_lossy()))), "cap-rec-choose"),
                btn("Open recordings folder", "cap-rec-open"),
                btn("Reset recordings folder to default", "cap-rec-reset"),
            ]
        }
        2 => {
            let all = util::on("capture-buttons", true);
            vec![
                Row::Header("Capture buttons"),
                toggle("Screenshot button in the menu bar", "", "capture-bar-shot", all),
                toggle("Record button in the menu bar", "", "capture-bar-rec", all),
                toggle("Screenshot tile in Control Center", "", "capture-tile-shot", all),
                toggle("Record tile in Control Center", "", "capture-tile-rec", all),
            ]
        }
        3 => vec![
            Row::Header("Capture and notes"),
            toggle("Screenshot actions", "Screenshot card and preview on the island", "island-screenshot", true),
            toggle("Screen recording controls", "Record card and live timer", "island-capture", true),
            toggle("Quick Note card", "The note shared with the dock widget", "island-card-note", true),
            toggle("Quick notes and reminders", "\"in 10 min\", \"at 5pm\", \"tomorrow 9am\"", "island-notes", true),
            Row::Pick { label: "Quick note shortcut", key: "hotkey-island-note" },
            toggle("Recent screenshots card", "Click for actions", "island-shotstrip", true),
            toggle("Share button (Nearby sharing)", "Copy and Open with, until the share sheet lands", "island-share", true),
            Row::Header("Files"),
            toggle("File shelf (drag files onto the island)", "Originals are never moved or deleted", "island-shelf", true),
            toggle("Drop actions (LocalSend, zip, copy path)", "", "island-actions", true),
            toggle("Download tracker", "Watches the Downloads folder", "island-downloads", true),
            Row::Header("Image and PDF tools"),
            toggle("Reduce file size card", "Originals are never changed", "island-imgreduce", false),
            toggle("Convert file card", "JPG, PNG, BMP, TIFF, GIF and PDF", "island-imgconvert", false),
            Row::Pick { label: "Size limit", key: "img-kb" },
            btn("Custom size limit…", "cap-img-kb"),
            Row::Pick { label: "Exact pixel size", key: "img-size" },
            btn("Custom pixel size…", "cap-img-size"),
            Row::Pick { label: "Resize", key: "img-fit" },
            Row::Pick { label: "Convert to", key: "img-format" },
            toggle("A4 pages in PDFs", "Off: pages sized from the pictures", "img-a4", true),
            btn(keep(match imaging::out_dir() {
                Some(d) => format!("Results folder: {}  (choose…)", util::short(&d.to_string_lossy())),
                None => "Results: next to the original  (choose a folder…)".into(),
            }), "cap-img-dir"),
            btn("Save results next to the original", "cap-img-dir-reset"),
        ],
        _ => vec![],
    }
}
/// Choices for a Settings picker key this section owns ("" / empty when not ours).
pub fn pick_opts(key: &str) -> &'static [(&'static str, &'static str)] {
    match key {
        "capture-delay" => &[("0", "No delay"), ("3", "3 seconds"), ("5", "5 seconds"), ("10", "10 seconds")],
        "hotkey-island-note" => &[("Ctrl+Alt+N", "Ctrl+Alt+N"), ("Ctrl+Alt+Shift+N", "Ctrl+Alt+Shift+N"), ("off", "Off")],
        "img-kb" => &[("20", "20 KB"), ("50", "50 KB"), ("100", "100 KB"), ("200", "200 KB"), ("500", "500 KB")],
        "img-size" => &[("keep", "Original size"), ("200x230", "Photo 200×230"), ("413x531", "35×45 mm"), ("140x60", "Sign 140×60"), ("300x300", "300×300")],
        "img-fit" => &[("fit", "Fit (white edges)"), ("crop", "Crop to fill")],
        "img-format" => &[("jpg", "JPG"), ("png", "PNG"), ("bmp", "BMP"), ("tiff", "TIFF"), ("gif", "GIF"), ("pdf", "PDF")],
        _ => &[],
    }
}
pub fn pick_default(key: &str) -> &'static str {
    match key {
        "capture-delay" => "0",
        "hotkey-island-note" => NOTE_KEY,
        "img-kb" => "50",
        "img-size" => "keep",
        "img-fit" => "fit",
        "img-format" => "jpg",
        _ => "",
    }
}
/// A Settings option changed (any key; ignore keys that are not ours).
pub fn option_changed(key: &str) {
    if msg().is_invalid() {
        return;
    }
    if cards::Kind::ALL.iter().any(|k| k.gate().0 == key) {
        sync_cards_for(key);
    }
    if key.starts_with("island") || key.starts_with("capture") || key.starts_with("hotkey") || key.starts_with("img-") {
        sync_watch();
        register_hotkey();
        redraw_island();
    }
}
fn sync_cards_for(key: &str) {
    for k in cards::Kind::ALL.into_iter().filter(|k| k.gate().0 == key) {
        crate::sec::stack::layout::set_shown(k.id(), util::on(key, k.gate().1));
        crate::app().cfg.reload();
    }
}
/// A Settings button with id `id` from settings_rows was pressed (ignore ids that are not ours).
pub fn button(id: &str) {
    match id {
        "cap-shots-choose" => util::pick_folder("shots", "Choose where MacDock saves screenshots (any drive)", Some(Kind::Shots.current())),
        "cap-shots-open" => Kind::Shots.open(),
        "cap-shots-reset" => Kind::Shots.reset(),
        "cap-rec-choose" => util::pick_folder("records", "Choose where MacDock saves recordings (any drive)", Some(Kind::Records.current())),
        "cap-rec-open" => Kind::Records.open(),
        "cap-rec-reset" => Kind::Records.reset(),
        "cap-img-dir" => util::pick_folder("images", "Folder for reduced and converted files", imaging::out_dir()),
        "cap-img-dir-reset" => util::set("img-dir", ""),
        "cap-img-kb" => notes::edit(notes::Purpose::Kb),
        "cap-img-size" => notes::edit(notes::Purpose::Pixels),
        _ => return,
    }
    sync_watch();
}

fn events() {
    for e in util::take() {
        match e {
            Ev::Toast(t) => popup::label_toast(&t),
            Ev::Pop(t, sub, kind) => {
                let color = [0xFF30D158u32, 0xFFFF9F0A, 0xFFFF453A][kind.min(2) as usize];
                if !island_note(&t, &sub, color, [3.0, 6.0, 5.0][kind.min(2) as usize]) {
                    popup::label_toast(&if sub.is_empty() { t } else { format!("{}: {}", t, sub) });
                }
            }
            Ev::Recorded(p) => {
                if std::fs::metadata(&p).map(|m| m.len() > 0).unwrap_or(false) {
                    popup::show_file(p, false, true);
                } else {
                    popup::label_toast("The recording wasn't saved");
                }
                sync_recording();
                repaint();
            }
            Ev::Thumb(key, px) => match key.split_once('|') {
                Some(("popup", p)) => popup::thumb_arrived(p, px),
                Some(("shelf", p)) => {
                    files::SHELF.with(|s| {
                        if let Some(i) = s.borrow_mut().items.iter_mut().find(|i| i.path == p) {
                            i.icon = px.and_then(Img::from_pixels);
                        }
                    });
                    repaint();
                }
                Some(("strip", p)) => {
                    if let Some(px) = px {
                        ST.with(|s| s.borrow_mut().strip.insert(p.to_string(), px));
                        THUMBS.fetch_add(1, Ordering::Relaxed);
                        repaint();
                    }
                }
                _ => {}
            },
            Ev::Downloaded(p) => {
                if util::on("island-downloads", true) {
                    let name = std::path::Path::new(&p).file_name().map(|n| n.to_string_lossy().into_owned()).unwrap_or_default();
                    island_note("Downloaded", &name, 0xFF0A84FF, 5.0);
                }
            }
            Ev::FolderPicked(what, p) => {
                let text = p.to_string_lossy().into_owned();
                match (what, util::problem(&p)) {
                    (_, Some(why)) => {
                        crate::util::log(&format!("folder {}: {}", text, why));
                        popup::label_toast("Can't save there: folder unchanged");
                    }
                    ("shots", None) => {
                        util::set("capture-folder", &text);
                        popup::label_toast(&format!("Screenshots save to {}", util::short(&text)));
                    }
                    ("records", None) => {
                        util::set("record-folder", &text);
                        popup::label_toast(&format!("Recordings save to {}", util::short(&text)));
                    }
                    (_, None) => util::set("img-dir", &text),
                }
                sync_watch();
            }
            Ev::Zipped(r) => files::zipped(r),
            Ev::Redraw => {
                let picked = imaging::PICKED.lock().unwrap().take();
                if let Some((convert, v)) = picked {
                    if convert {
                        imaging::convert_files(v);
                    } else {
                        imaging::reduce_files(v);
                    }
                }
                repaint();
            }
        }
    }
    // the panel closes right away; the capture follows when the timer fires
    if ST.with(|s| !s.borrow().after.is_empty()) {
        close_panel();
    }
}

/// Once a second: reminders, the recording state, and a live repaint while something moves by itself.
fn tick() {
    sync_recording();
    register_hotkey();
    let a = crate::app();
    // A due reminder waits while the panel or a notification is up, then alerts once.
    let quiet = a.island.mode == crate::island::Mode::Idle && a.cfg.s.island_on && !a.fullscreen && !notes::editing();
    if quiet && util::on("island-notes", true) {
        if let Some(n) = notes::take_due() {
            unsafe {
                let _ = windows::Win32::System::Diagnostics::Debug::MessageBeep(MB_ICONASTERISK);
            }
            let t = files::shorten(&n.text, 22, 21, 0);
            island_note(&t, &notes::clock(n.due), notes::YELLOW, 12.0);
        }
    }
    // spinning download ring and the clocks: repaint at the refresh timer only while visible
    let live = a.island.mode == crate::island::Mode::Center && (files::DOWNLOADS.lock().unwrap().iter().any(|d| !d.done) || shot::recording());
    unsafe {
        if live {
            SetTimer(Some(msg()), T_LIVE, 100, None);
        } else {
            let _ = KillTimer(Some(msg()), T_LIVE);
        }
    }
}

unsafe fn msg_proc(h: HWND, m: u32, wp: WPARAM, lp: LPARAM) -> LRESULT {
    match m {
        util::WM_EV => events(),
        WM_TIMER => match wp.0 {
            shot::T_WAIT => shot::wait_tick(),
            T_TICK => tick(),
            T_LIVE => repaint(),
            T_AFTER => {
                let _ = KillTimer(Some(h), T_AFTER);
                let todo = ST.with(|s| std::mem::take(&mut s.borrow_mut().after));
                for f in todo {
                    f();
                }
            }
            _ => {}
        },
        WM_HOTKEY if wp.0 as i32 == HK_NOTE => {
            close_panel();
            notes::edit(notes::Purpose::NewReminder);
        }
        _ => return DefWindowProcW(h, m, wp, lp),
    }
    LRESULT(0)
}

/// Window procedure for windows this section creates with ids in its range (see ext.rs).
pub unsafe fn proc(h: HWND, m: u32, wp: WPARAM, lp: LPARAM, id: isize) -> LRESULT {
    match id {
        ID_CAPTURE => msg_proc(h, m, wp, lp),
        ID_POPUP => popup::proc(h, m, wp, lp),
        ID_TOAST => popup::label_proc(h, m, wp, lp),
        ID_PICKER => picker::proc(h, m, wp, lp),
        ID_EDITOR => notes::proc(h, m, wp, lp),
        _ => DefWindowProcW(h, m, wp, lp),
    }
}
/// Island cards (Smart Stack tiles) this section provides.
pub fn cards() -> Vec<Box<dyn Card>> {
    cards::all()
}
