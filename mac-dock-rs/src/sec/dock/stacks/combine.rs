//! Dragging one dock app onto another (C# CanCombine / SwapEdge / UpdateCombine / Combine). The dragged app joins
//! the item it rests on for 300 ms; the target is highlighted by an overlay window.
use super::overlay::Overlay;
use crate::dock::{Item, Kind};
use crate::gfx::argb;
use std::cell::RefCell;
use std::time::Instant;

const COMBINE_MS: u128 = 300;

struct State {
    candidate: Option<String>,
    since: Instant,
    hot: Option<(String, String)>, // (dragged target, target item)
    hilite: Overlay,
}

thread_local! {
    static STATE: RefCell<Option<State>> = const { RefCell::new(None) };
}

fn with<R>(f: impl FnOnce(&mut State) -> R) -> R {
    STATE.with(|s| f(s.borrow_mut().get_or_insert_with(|| State { candidate: None, since: Instant::now(), hot: None, hilite: Overlay::new(super::ID_HILITE) })))
}

fn can_combine(drag: &Item, t: &Item) -> bool {
    drag.key != t.key && drag.pinned && drag.kind == Kind::App && !super::folders::is_app_folder(&drag.target) && t.pinned && !t.leaving && (t.kind == Kind::App || super::folders::is_app_folder(&t.target)) && super::folders::folders_on()
}

/// Where a neighbour gives way while reordering, as a fraction of its width: its middle, or (when the dragged app
/// could join it) near its far edge.
pub fn swap_edge(drag: &Item, t: &Item, left_neighbour: bool) -> f32 {
    if can_combine(drag, t) { if left_neighbour { 0.2 } else { 0.8 } } else { 0.5 }
}

/// Call every dock frame while an item is dragged. `x` = cursor x in dock window coordinates, `out` = the drag has
/// left the dock. Returns true while the dock must keep ticking (dwell running).
pub fn update(items: &[Item], drag_key: &str, x: f32, out: bool) -> bool {
    let Some(drag) = items.iter().find(|i| i.key == drag_key) else {
        cancel();
        return false;
    };
    let over = if out {
        None
    } else {
        items.iter().find(|t| {
            let left = t.x - t.off.v;
            can_combine(drag, t) && x >= left + t.sz * 0.2 && x <= left + t.sz * 0.8
        })
    };
    with(|s| {
        let key = over.map(|t| t.key.clone());
        if key != s.candidate {
            s.candidate = key;
            s.since = Instant::now();
        }
        let hot = over.filter(|_| s.since.elapsed().as_millis() >= COMBINE_MS);
        s.hot = hot.map(|t| (drag.target.clone(), t.target.clone()));
        match hot {
            Some(t) => {
                let sc = crate::app().scale;
                let r = super::geom::dock_rect();
                let pad = (5.0 * sc).round();
                let (ix, iy) = (r.left as f32 + t.x, super::geom::icon_bottom() - t.sz);
                let (wx, wy) = ((ix - pad - 2.0).floor() as i32, (iy - pad - 2.0).floor() as i32);
                let side = (t.sz + 2.0 * pad + 4.0).ceil() as i32;
                let sz = t.sz;
                s.hilite.show(wx, wy, side, side, 255, |g| {
                    let (x, y, w) = (ix - wx as f32 - pad, iy - wy as f32 - pad, sz + 2.0 * pad);
                    g.fill_round(x, y, w, w, 14.0 * sc, argb(70, 255, 255, 255));
                    // keep the icon itself untinted: the C# fill sits underneath it
                    let inset = sz * 0.12;
                    g.clip((x + pad + inset) as i32, (y + pad + inset) as i32, (sz - 2.0 * inset) as i32, (sz - 2.0 * inset) as i32);
                    g.clear(0);
                    g.unclip();
                    g.stroke_round(x, y, w, w, 14.0 * sc, 2.0, argb(190, 255, 255, 255));
                });
            }
            None => s.hilite.hide(),
        }
        s.candidate.is_some() && s.hot.is_none()
    })
}

/// True while the dragged icon would join the item under it (draw it at 70 % so the target shows).
pub fn hot() -> bool {
    with(|s| s.hot.is_some())
}

pub fn cancel() {
    with(|s| {
        s.candidate = None;
        s.hot = None;
        s.hilite.hide();
    });
}

/// The drag ended. True = it made or grew a folder (the dock must not reorder or unpin).
pub fn release() -> bool {
    let hot = with(|s| s.hot.take());
    cancel();
    match hot {
        Some((dragged, target)) => {
            super::folders::combine(&dragged, &target);
            true
        }
        None => false,
    }
}
