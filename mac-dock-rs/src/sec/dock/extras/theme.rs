//! C# WindowTheme.cs: macOS-style window chrome through supported APIs only (no injection, no hooking of other
//! processes). DWM attributes style other apps' title bars; ordinary Win32 title bars also get an overlay with the
//! title and the red / yellow / green buttons, which send the standard system commands. OFF by default (the C# build
//! never installs it); switching it off or quitting hands the system defaults back.
//! "@windowtheme exclude app.exe" in dock.txt skips a program.
//! Difference from C#: HTTRANSPARENT cannot pass clicks to another process, so the overlay is click-through and only
//! becomes clickable while the pointer is on the buttons or over the old native buttons.
use crate::gfx::*;
use crate::sys::{exe_of_pid, hv, hw};
use crate::util::*;
use crate::win;
use std::cell::RefCell;
use std::collections::HashMap;
use std::sync::atomic::{AtomicBool, Ordering};
use windows::core::BOOL;
use windows::Win32::Foundation::*;
use windows::Win32::Graphics::Dwm::*;
use windows::Win32::System::Threading::GetCurrentProcessId;
use windows::Win32::UI::Accessibility::*;
use windows::Win32::UI::Controls::WM_MOUSELEAVE;
use windows::Win32::UI::HiDpi::GetDpiForWindow;
use windows::Win32::UI::Input::KeyboardAndMouse::*;
use windows::Win32::UI::WindowsAndMessaging::*;

const MAX_OVERLAYS: usize = 32;
/// Programs that draw their own title bar (or are not ordinary windows): DWM styling only.
const CUSTOM_CHROME: [&str; 18] = ["Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "ApplicationFrameWindow", "Windows.UI.Core.CoreWindow", "CabinetWClass", "Chrome_WidgetWin", "MozillaWindowClass", "WinUIDesktopWin32WindowClass", "Microsoft.UI.Content", "XLMAIN", "OpusApp", "ConsoleWindowClass", "CASCADIA_HOSTING_WINDOW_CLASS", "Qt6QWindowIcon", "SDL_app", "GLFW"];

#[derive(Clone, PartialEq, Default)]
struct Info {
    x: i32,
    y: i32,
    w: i32,
    h: i32,
    dead_from: i32, // x (relative) where the old native buttons start
    dpi: u32,
    active: bool,
    maximized: bool,
    can_min: bool,
    can_max: bool,
    dark: bool,
    title: String,
}

struct Overlay {
    hwnd: isize,
    info: Info,
    gfx: Option<Gfx>,
    shown: bool,
    pressed: i32,
    group_hover: bool,
    symbol: f32, // 0..1 fade of the x / minus / plus symbols
    interactive: bool,
}

#[derive(Default)]
struct State {
    hooks: Vec<isize>,
    overlays: HashMap<isize, Overlay>, // target window -> overlay
    styled: HashMap<isize, (bool, i32)>, // target -> (styled for dark, original immersive-dark value)
    excluded: Vec<String>,
    dark: bool,
}

thread_local! {
    static STATE: RefCell<Option<State>> = const { RefCell::new(None) };
}
static CURSOR_PENDING: AtomicBool = AtomicBool::new(false);
static ANIM: AtomicBool = AtomicBool::new(false);
static FRAME_PENDING: AtomicBool = AtomicBool::new(false);

fn with<R>(f: impl FnOnce(&mut State) -> R) -> Option<R> {
    // events are queued through the worker window, so a busy state only means a nested message loop: skip then
    STATE.with(|s| s.try_borrow_mut().ok().and_then(|mut s| s.as_mut().map(f)))
}

unsafe extern "system" fn on_win_event(_h: HWINEVENTHOOK, ev: u32, hwnd: HWND, id_obj: i32, id_child: i32, _t: u32, _ms: u32) {
    if id_obj == OBJID_CURSOR.0 {
        if !CURSOR_PENDING.swap(true, Ordering::SeqCst) {
            super::post(super::MSG_THEME_EVENT, 0, 0);
        }
        return;
    }
    if hwnd.is_invalid() || (ev >= 0x8000 && (id_obj != 0 || id_child != 0)) {
        return; // only the window itself, not its caret / children
    }
    super::post(super::MSG_THEME_EVENT, hwnd.0 as usize, ev as isize);
}

unsafe extern "system" fn enum_cb(h: HWND, lp: LPARAM) -> BOOL {
    (*(lp.0 as *mut Vec<isize>)).push(h.0 as isize);
    true.into()
}

pub fn install() {
    if STATE.with(|s| s.borrow().is_some()) {
        return;
    }
    let mut st = State { dark: crate::app().cfg.s.dark, ..Default::default() };
    if let Ok(t) = std::fs::read_to_string(crate::app().cfg.path("dock.txt")) {
        for l in t.lines() {
            let l = l.trim().to_lowercase();
            if let Some(rest) = l.strip_prefix("@windowtheme") {
                if let Some(exe) = rest.trim().trim_start_matches('=').trim().strip_prefix("exclude ") {
                    st.excluded.push(exe.trim().to_string());
                }
            }
        }
    }
    unsafe {
        for (min, max) in [(0x0003u32, 0x0003u32), (0x000B, 0x000B), (0x0016, 0x0017), (0x8000, 0x8003), (0x800B, 0x800C), (0x8017, 0x8018)] {
            let h = SetWinEventHook(min, max, None, Some(on_win_event), 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
            st.hooks.push(h.0 as isize);
        }
    }
    STATE.with(|s| *s.borrow_mut() = Some(st));
    let mut all: Vec<isize> = vec![];
    unsafe {
        let _ = EnumWindows(Some(enum_cb), LPARAM(&mut all as *mut _ as isize));
    }
    with(|st| {
        for h in all {
            update(st, h);
        }
        log(&format!("window theme installed, {} overlays", st.overlays.len()));
    });
}

pub fn uninstall() {
    let Some(st) = STATE.with(|s| s.borrow_mut().take()) else { return };
    ANIM.store(false, Ordering::SeqCst);
    unsafe {
        for h in st.hooks {
            let _ = UnhookWinEvent(HWINEVENTHOOK(h as *mut _));
        }
        for (_, o) in st.overlays {
            let _ = DestroyWindow(hw(o.hwnd));
        }
        // hand the system defaults back
        for (h, (_, immersive)) in st.styled {
            if !IsWindow(Some(hw(h))).as_bool() {
                continue;
            }
            set_attr(h, 34, -1); // DWMWA_COLOR_DEFAULT
            set_attr(h, 35, -1);
            set_attr(h, 36, -1);
            set_attr(h, 33, 0);
            set_attr(h, 20, immersive);
        }
    }
}

/// The user switched between light and dark: restyle everything.
pub fn watch_theme() {
    let dark = crate::app().cfg.s.dark;
    with(|st| {
        if st.dark != dark {
            st.dark = dark;
            for v in st.styled.values_mut() {
                v.0 = !dark;
            }
            let mut keys: Vec<isize> = st.styled.keys().copied().collect();
            keys.extend(st.overlays.keys().copied());
            for h in keys {
                update(st, h);
            }
        }
    });
}

pub fn on_event(h: isize, ev: u32) {
    if h == 0 {
        CURSOR_PENDING.store(false, Ordering::SeqCst);
        with(cursor_moved);
        return;
    }
    with(|st| match ev {
        0x0003 => {
            let mut keys: Vec<isize> = st.overlays.keys().copied().collect();
            if !keys.contains(&h) {
                keys.push(h);
            }
            for k in keys {
                update(st, k);
            }
        }
        // destroy, hide, cloaked, minimize start
        0x8001 | 0x8003 | 0x8017 | 0x0016 => remove(st, h),
        0x800B | 0x800C => {
            if st.overlays.contains_key(&h) || (ev == 0x800B && is_root_visible(h)) {
                update(st, h);
            }
        }
        // create / show / uncloak / minimize end / move-size end
        _ => {
            if unsafe { GetAncestor(hw(h), GA_ROOT) } == hw(h) {
                update(st, h);
            }
        }
    });
}

fn is_root_visible(h: isize) -> bool {
    unsafe { GetAncestor(hw(h), GA_ROOT) == hw(h) && IsWindowVisible(hw(h)).as_bool() }
}

fn remove(st: &mut State, h: isize) {
    if let Some(o) = st.overlays.remove(&h) {
        unsafe {
            let _ = DestroyWindow(hw(o.hwnd));
        }
    }
}

enum Class {
    None,
    Styled,
    Standard,
}

fn classify(st: &State, h: isize) -> Class {
    unsafe {
        let w = hw(h);
        if !IsWindow(Some(w)).as_bool() || !IsWindowVisible(w).as_bool() || IsIconic(w).as_bool() {
            return Class::None;
        }
        // top-level, no owner (dialogs are left alone)
        if GetAncestor(w, GA_ROOT) != w || GetWindow(w, GW_OWNER).map(|o| !o.is_invalid()).unwrap_or(false) {
            return Class::None;
        }
        let (style, ex) = (GetWindowLongPtrW(w, GWL_STYLE) as u32, GetWindowLongPtrW(w, GWL_EXSTYLE) as u32);
        if style & WS_CAPTION.0 != WS_CAPTION.0 || style & WS_CHILD.0 != 0 {
            return Class::None;
        }
        if ex & (WS_EX_TOOLWINDOW.0 | WS_EX_NOACTIVATE.0) != 0 && ex & WS_EX_APPWINDOW.0 == 0 {
            return Class::None;
        }
        let mut pid = 0u32;
        GetWindowThreadProcessId(w, Some(&mut pid));
        if pid == GetCurrentProcessId() {
            return Class::None;
        }
        let mut cloaked = 0u32;
        if DwmGetWindowAttribute(w, DWMWA_CLOAKED, &mut cloaked as *mut _ as *mut _, 4).is_ok() && cloaked != 0 {
            return Class::None;
        }
        let exe = exe_of_pid(pid);
        let name = exe.rsplit('\\').next().unwrap_or("");
        if !name.is_empty() && st.excluded.iter().any(|e| e == name) {
            return Class::None;
        }
        let mut r = RECT::default();
        if GetWindowRect(w, &mut r).is_err() || r.right - r.left < 140 || r.bottom - r.top < 60 {
            return Class::None;
        }
        let mut cls = [0u16; 128];
        let n = GetClassNameW(w, &mut cls);
        let c = String::from_utf16_lossy(&cls[..n.max(0) as usize]);
        if CUSTOM_CHROME.iter().any(|x| c.starts_with(x)) { Class::Styled } else { Class::Standard }
    }
}

/// Where the standard title bar is, in screen pixels.
fn measure(h: isize, dark: bool) -> Option<Info> {
    unsafe {
        let w = hw(h);
        let mut wr = RECT::default();
        GetWindowRect(w, &mut wr).ok()?;
        let mut fb = RECT::default();
        if DwmGetWindowAttribute(w, DWMWINDOWATTRIBUTE(9), &mut fb as *mut _ as *mut _, 16).is_err() {
            fb = wr;
        }
        let mut cb = RECT::default();
        DwmGetWindowAttribute(w, DWMWINDOWATTRIBUTE(5), &mut cb as *mut _ as *mut _, 16).ok()?;
        if cb.bottom <= 0 {
            return None;
        }
        let max = IsZoomed(w).as_bool();
        let dpi = match GetDpiForWindow(w) { d if d >= 48 => d, _ => 96 };
        let inset = if max { 0 } else { 1 }; // keep the 1 px DWM border visible
        let bottom = wr.top + cb.bottom; // cb is relative to the window rectangle
        let (x, y) = (fb.left + inset, fb.top + inset);
        let (ww, hh) = (fb.right - fb.left - inset * 2, bottom - y);
        if ww < 100 || !(16..=120).contains(&hh) {
            return None;
        }
        let style = GetWindowLongPtrW(w, GWL_STYLE) as u32;
        let mut t = [0u16; 256];
        let n = InternalGetWindowText(w, &mut t); // no message: safe with frozen apps
        Some(Info { x, y, w: ww, h: hh, dead_from: (wr.left + cb.left - x).max(60), dpi, active: GetForegroundWindow() == w, maximized: max, can_min: style & WS_MINIMIZEBOX.0 != 0, can_max: style & WS_MAXIMIZEBOX.0 != 0, dark, title: String::from_utf16_lossy(&t[..n.max(0) as usize]) })
    }
}

fn surface(dark: bool, active: bool) -> u32 {
    match (dark, active) {
        (true, true) => 0xFF2D2D30,
        (true, false) => 0xFF262629,
        (false, true) => 0xFFE9E9EC,
        (false, false) => 0xFFF3F3F5,
    }
}
fn title_text(dark: bool, active: bool) -> u32 {
    match (dark, active) {
        (true, true) => 0xFFECECEE,
        (true, false) => 0xFF8C8C91,
        (false, true) => 0xFF262629,
        (false, false) => 0xFF9A9A9F,
    }
}
fn colorref(c: u32) -> i32 {
    (((c >> 16) & 0xFF) | (c & 0xFF00) | ((c & 0xFF) << 16)) as i32
}
unsafe fn set_attr(h: isize, attr: i32, v: i32) {
    let _ = DwmSetWindowAttribute(hw(h), DWMWINDOWATTRIBUTE(attr), &v as *const _ as *const _, 4);
}

/// DWM attributes: dark/light title bar, rounded corners, flat caption colour, thin border.
fn style(st: &mut State, h: isize) {
    let dark = st.dark;
    let old = match st.styled.get(&h) {
        Some(&(d, _)) if d == dark => return,
        Some(&(_, original)) => original,
        None => {
            let mut v = 0i32;
            unsafe {
                let _ = DwmGetWindowAttribute(hw(h), DWMWINDOWATTRIBUTE(20), &mut v as *mut _ as *mut _, 4);
            }
            v
        }
    };
    if st.styled.len() > 2048 {
        st.styled.retain(|k, _| unsafe { IsWindow(Some(hw(*k))).as_bool() });
    }
    st.styled.insert(h, (dark, old));
    unsafe {
        set_attr(h, 20, dark as i32);
        set_attr(h, 33, 2); // DWMWCP_ROUND
        set_attr(h, 34, colorref(if dark { 0xFF4A4A4E } else { 0xFFD2D2D6 }));
        set_attr(h, 35, colorref(surface(dark, true)));
        set_attr(h, 36, colorref(title_text(dark, true)));
    }
}

fn update(st: &mut State, h: isize) {
    let kind = classify(st, h);
    if matches!(kind, Class::None) {
        remove(st, h);
        return;
    }
    style(st, h);
    if !matches!(kind, Class::Standard) {
        remove(st, h);
        return;
    }
    let Some(info) = measure(h, st.dark) else {
        remove(st, h);
        return;
    };
    if !st.overlays.contains_key(&h) {
        if st.overlays.len() >= MAX_OVERLAYS {
            return;
        }
        let o = hv(win::create(super::ID_CAPTION, true, false, true, true, info.x, info.y, info.w, info.h));
        st.overlays.insert(h, Overlay { hwnd: o, info: Info::default(), gfx: None, shown: false, pressed: -1, group_hover: false, symbol: 0.0, interactive: false });
    }
    let Some(o) = st.overlays.get_mut(&h) else { return };
    let same = o.info == info;
    let same_shape = (o.info.x, o.info.y, o.info.w, o.info.h) == (info.x, info.y, info.w, info.h);
    o.info = info;
    if !same || !o.shown {
        render(o);
    }
    if !o.shown || !same_shape || !same {
        place(o, h);
    }
}

/// Directly above its window in z-order (so windows in front still cover it).
fn place(o: &mut Overlay, target: isize) {
    unsafe {
        let topmost = GetWindowLongPtrW(hw(target), GWL_EXSTYLE) as u32 & WS_EX_TOPMOST.0 != 0;
        let mut above = if topmost { HWND_TOPMOST } else { GetWindow(hw(target), GW_HWNDPREV).unwrap_or(HWND_TOP) };
        if above == hw(o.hwnd) {
            above = HWND_TOP;
        }
        let _ = SetWindowPos(hw(o.hwnd), Some(above), 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        o.shown = true;
    }
}

fn scale(i: &Info) -> f32 {
    i.dpi as f32 / 96.0
}
/// Circle `n`: (x, y, diameter).
fn circle(i: &Info, n: i32) -> (f32, f32, f32) {
    let s = scale(i);
    let (d, gap) = (12.0 * s, 8.0 * s);
    ((13.0 * s + n as f32 * (d + gap)).round(), ((i.h as f32 - d) / 2.0).round(), d.round())
}
fn hit_button(i: &Info, x: i32, y: i32) -> i32 {
    let f = (3.0 * scale(i)).round();
    for n in 0..3 {
        let (cx, cy, d) = circle(i, n);
        if (x as f32) >= cx - f && (x as f32) < cx + d + f && (y as f32) >= cy - f && (y as f32) < cy + d + f {
            return n;
        }
    }
    -1
}
/// The button box (all three circles plus the gaps between them).
fn in_lights_box(i: &Info, x: i32, y: i32) -> bool {
    let s = scale(i);
    let (d, gap) = (12.0 * s, 8.0 * s);
    let (l, r) = (11.0 * s, 15.0 * s + 3.0 * d + 2.0 * gap);
    (x as f32) >= l && (x as f32) <= r && (y as f32 - i.h as f32 / 2.0).abs() <= d
}
fn catches(i: &Info, x: i32, y: i32) -> bool {
    hit_button(i, x, y) >= 0 || in_lights_box(i, x, y) || (x >= i.dead_from && x < i.w && y >= 0 && y < i.h)
}

fn set_interactive(o: &mut Overlay, on: bool) {
    if o.interactive == on {
        return;
    }
    o.interactive = on;
    unsafe {
        let ex = GetWindowLongPtrW(hw(o.hwnd), GWL_EXSTYLE);
        let t = WS_EX_TRANSPARENT.0 as isize;
        SetWindowLongPtrW(hw(o.hwnd), GWL_EXSTYLE, if on { ex & !t } else { ex | t });
    }
}

fn cursor_moved(st: &mut State) {
    let p = crate::sys::cursor_pos();
    let top = unsafe { GetAncestor(WindowFromPoint(p), GA_ROOT) };
    for (target, o) in st.overlays.iter_mut() {
        let (x, y) = (p.x - o.info.x, p.y - o.info.y);
        let inside = x >= 0 && y >= 0 && x < o.info.w && y < o.info.h;
        // only when nothing else covers the title bar here
        let on = inside && catches(&o.info, x, y) && (top == hw(*target) || top == hw(o.hwnd));
        if on != o.interactive {
            set_interactive(o, on);
            if !on && (o.group_hover || o.pressed >= 0) {
                o.group_hover = false;
                o.pressed = -1;
                render(o);
                wake();
            }
        }
    }
}

fn render(o: &mut Overlay) {
    let i = o.info.clone();
    if o.gfx.as_ref().map(|g| (g.w, g.h) != (i.w, i.h)).unwrap_or(true) {
        o.gfx = Gfx::new(i.w, i.h);
    }
    let Some(g) = o.gfx.as_mut() else { return };
    g.clear(0);
    let s = scale(&i);
    let (w, h) = (i.w as f32, i.h as f32);
    // title bar surface: top corners follow the window's rounded corners (8 px at 100%)
    if i.maximized {
        g.fill_rect(0.0, 0.0, w, h, surface(i.dark, i.active));
    } else {
        g.fill_round(0.0, 0.0, w, h + 16.0 * s, 8.0 * s, surface(i.dark, i.active));
    }
    g.line(0.0, h - 0.5, w, h - 0.5, 1.0, argb(if i.dark { 70 } else { 48 }, 0, 0, 0));
    // title, centred in the bar (but never under the buttons)
    let c2 = circle(&i, 2);
    let (left, right) = (c2.0 + c2.2 + 14.0 * s, i.dead_from as f32 - 8.0 * s);
    if !i.title.is_empty() && right - left > 40.0 {
        let half = (w / 2.0 - left).min(right - w / 2.0).max(20.0);
        g.text(&safe_text(&i.title), w / 2.0 - half, 0.0, half * 2.0, h, 12.7 * s, true, 1, true, false, title_text(i.dark, i.active));
    }
    for n in 0..3 {
        draw_light(g, &i, n, o.pressed, o.group_hover, o.symbol);
    }
    g.present_layered(hw(o.hwnd), i.x, i.y, 255);
}

fn draw_light(g: &mut Gfx, i: &Info, n: i32, pressed: i32, hover: bool, symbol: f32) {
    let (x, y, d) = circle(i, n);
    let s = scale(i);
    let active = i.active || hover; // macOS keeps the colours while hovering an inactive window
    let enabled = n == 0 || if n == 1 { i.can_min } else { i.can_max };
    let base = [0xFFFF5F57u32, 0xFFFEBC2E, 0xFF28C840][n as usize];
    let (fill, edge) = if !enabled || !active {
        if i.dark { (0xFF57575B, 0xFF6A6A6E) } else { (0xFFCFCFD3, 0xFFB9B9BD) }
    } else {
        let f = if pressed == n {
            let m = |sh: u32| ((((base >> sh) & 0xFF) as f32 * 0.78) as u32) << sh;
            0xFF000000 | m(16) | m(8) | m(0)
        } else {
            base
        };
        (f, argb(90, 0, 0, 0))
    };
    let (cx, cy) = (x + d / 2.0, y + d / 2.0);
    g.fill_circle(cx, cy, d / 2.0, fill);
    g.stroke_circle(cx, cy, d / 2.0 - 0.4, (s * 0.75).max(1.0), edge);
    if symbol > 0.02 && enabled && active {
        let c = argb((symbol * 190.0).round() as u8, 40, 14, 12);
        let (wd, u) = ((s * 1.15).max(1.2), d * 0.19);
        if n == 0 {
            g.line(cx - u, cy - u, cx + u, cy + u, wd, c);
            g.line(cx - u, cy + u, cx + u, cy - u, wd, c);
        } else if n == 1 {
            g.line(cx - u * 1.25, cy, cx + u * 1.25, cy, wd, c);
        } else if i.maximized {
            // restore: two arrows pointing in
            g.line(cx - u * 1.1, cy + u * 1.1, cx + u * 0.1, cy - u * 0.1, wd, c);
            g.line(cx + u * 1.1, cy - u * 1.1, cx - u * 0.1, cy + u * 0.1, wd, c);
            arrow(g, c, cx - u * 0.1, cy + u * 0.1, false, u);
            arrow(g, c, cx + u * 0.1, cy - u * 0.1, true, u);
        } else {
            // zoom: two arrows pointing out
            arrow(g, c, cx + u * 1.35, cy - u * 1.35, true, u);
            arrow(g, c, cx - u * 1.35, cy + u * 1.35, false, u);
            g.line(cx - u * 0.8, cy + u * 0.8, cx + u * 0.8, cy - u * 0.8, wd, c);
        }
    }
}

/// A small filled right triangle at (x, y) pointing up-right or down-left.
fn arrow(g: &mut Gfx, c: u32, x: f32, y: f32, up: bool, u: f32) {
    let k = u * 1.15;
    let p = if up {
        [(x + k * 0.3, y - k * 0.3), (x - k * 0.9, y - k * 0.3), (x + k * 0.3, y + k * 0.9)]
    } else {
        [(x - k * 0.3, y + k * 0.3), (x + k * 0.9, y + k * 0.3), (x - k * 0.3, y - k * 0.9)]
    };
    g.fill_poly(&p, c);
}

/// Starts the vsync-paced fade (one step per compositor frame, so it follows the monitor's refresh rate).
fn wake() {
    if ANIM.swap(true, Ordering::SeqCst) {
        return;
    }
    LAST_FRAME.with(|l| l.set(None));
    FRAME_PENDING.store(false, Ordering::SeqCst);
    std::thread::spawn(|| {
        let t = std::time::Instant::now();
        while ANIM.load(Ordering::SeqCst) && t.elapsed().as_secs() < 2 {
            if unsafe { DwmFlush() }.is_err() {
                std::thread::sleep(std::time::Duration::from_millis(7));
            }
            if !FRAME_PENDING.swap(true, Ordering::SeqCst) {
                super::post(super::MSG_THEME_FRAME, 0, 0);
            }
        }
        ANIM.store(false, Ordering::SeqCst);
    });
}

thread_local! {
    static LAST_FRAME: std::cell::Cell<Option<std::time::Instant>> = const { std::cell::Cell::new(None) };
}

pub fn frame() {
    FRAME_PENDING.store(false, Ordering::SeqCst);
    let now = std::time::Instant::now();
    let real = LAST_FRAME.with(|l| l.replace(Some(now))).map(|p| now.duration_since(p).as_secs_f32()).unwrap_or(1.0);
    let dt = crate::clock::frame_dt(real);
    with(|st| {
        let mut moving = false;
        for o in st.overlays.values_mut() {
            let goal = if o.group_hover { 1.0 } else { 0.0 };
            if o.symbol == goal {
                continue;
            }
            // ~80 ms ease
            o.symbol += (goal - o.symbol) * (dt / 0.08).min(1.0);
            if (goal - o.symbol).abs() < 0.02 {
                o.symbol = goal;
            } else {
                moving = true;
            }
            render(o);
        }
        if !moving {
            ANIM.store(false, Ordering::SeqCst);
        }
    });
}

/// Window procedure of the overlays.
pub unsafe fn proc(h: HWND, m: u32, _wp: WPARAM, lp: LPARAM) -> Option<LRESULT> {
    let me = h.0 as isize;
    match m {
        WM_MOUSEACTIVATE => return Some(LRESULT(MA_NOACTIVATE as isize)),
        WM_MOUSEMOVE | WM_MOUSELEAVE | WM_LBUTTONDOWN | WM_LBUTTONUP => {}
        _ => return None,
    }
    let (x, y) = win::lparam_xy(lp);
    let mut act: Option<(isize, i32)> = None;
    with(|st| {
        let Some((target, o)) = st.overlays.iter_mut().find(|(_, o)| o.hwnd == me) else { return };
        match m {
            WM_MOUSEMOVE => {
                let mut t = TRACKMOUSEEVENT { cbSize: std::mem::size_of::<TRACKMOUSEEVENT>() as u32, dwFlags: TME_LEAVE, hwndTrack: h, dwHoverTime: 0 };
                let _ = TrackMouseEvent(&mut t);
                let over = in_lights_box(&o.info, x, y);
                if over != o.group_hover {
                    o.group_hover = over;
                    render(o);
                    wake();
                }
            }
            WM_MOUSELEAVE => {
                if o.group_hover || o.pressed >= 0 {
                    o.group_hover = false;
                    o.pressed = -1;
                    render(o);
                    wake();
                }
                set_interactive(o, false);
            }
            WM_LBUTTONDOWN => {
                let b = hit_button(&o.info, x, y);
                if b >= 0 && (b == 0 || if b == 1 { o.info.can_min } else { o.info.can_max }) {
                    o.pressed = b;
                    render(o);
                    SetCapture(h);
                }
            }
            _ => {
                let was = std::mem::replace(&mut o.pressed, -1);
                if was >= 0 && hit_button(&o.info, x, y) == was {
                    act = Some((*target, was));
                }
                render(o);
            }
        }
    });
    // outside the borrow: ReleaseCapture sends messages
    if m == WM_LBUTTONUP {
        let _ = ReleaseCapture();
    }
    if let Some((target, b)) = act {
        perform(target, b);
    }
    Some(LRESULT(0))
}

/// The three actions, as standard system commands (exactly what the native buttons send).
pub fn perform(target: isize, button: i32) {
    unsafe {
        let cmd = match button {
            0 => SC_CLOSE,
            1 => SC_MINIMIZE,
            _ => if IsZoomed(hw(target)).as_bool() { SC_RESTORE } else { SC_MAXIMIZE },
        };
        let _ = PostMessageW(Some(hw(target)), WM_SYSCOMMAND, WPARAM(cmd as usize), LPARAM(0));
    }
}
