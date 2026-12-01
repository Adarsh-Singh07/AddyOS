//! A small click-through per-pixel-alpha window (stack tile, drag ghost, combine highlight).
use crate::gfx::Gfx;
use windows::Win32::Foundation::*;
use windows::Win32::UI::WindowsAndMessaging::*;

pub struct Overlay {
    id: isize,
    hwnd: HWND,
    gfx: Option<Gfx>,
    shown: bool,
}

impl Overlay {
    pub fn new(id: isize) -> Overlay {
        Overlay { id, hwnd: HWND::default(), gfx: None, shown: false }
    }
    /// Draw a `w` x `h` frame with `draw` and show it with its top-left at screen (x, y).
    pub fn show(&mut self, x: i32, y: i32, w: i32, h: i32, alpha: u8, draw: impl FnOnce(&mut Gfx)) {
        let (w, h) = (w.max(1), h.max(1));
        if self.gfx.as_ref().map(|g| (g.w, g.h)) != Some((w, h)) {
            self.gfx = Gfx::new(w, h);
        }
        let Some(g) = self.gfx.as_mut() else { return };
        g.clear(0);
        draw(g);
        if self.hwnd.is_invalid() {
            self.hwnd = crate::win::create(self.id, true, true, true, true, x, y, w, h);
        }
        g.present_layered(self.hwnd, x, y, alpha);
        if !self.shown {
            self.shown = true;
            crate::win::set_pos(self.hwnd, 0, 0, 0, 0, Some(HWND_TOPMOST), SWP_NOMOVE | SWP_NOSIZE);
            crate::win::show_noactivate(self.hwnd);
        }
    }
    /// Move an already drawn frame (no pixel work besides the upload).
    pub fn move_to(&mut self, x: i32, y: i32, alpha: u8) {
        if let (true, Some(g)) = (self.shown, self.gfx.as_ref()) {
            g.present_layered(self.hwnd, x, y, alpha);
        }
    }
    pub fn shown(&self) -> bool {
        self.shown
    }
    pub fn hide(&mut self) {
        if self.shown {
            self.shown = false;
            crate::win::hide(self.hwnd);
        }
    }
}
