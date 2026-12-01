//! Which card goes where (C# IslandCardOrder.cs, IslandRows.cs, IslandTileSize.cs). Same dock.txt keys:
//! island-stack, island-card-order, island-cards-off, island-rows, island-row2..6, island-tile-size.
use crate::ext::TileSize;
use crate::*;

pub const MAX_ROWS: usize = 6;
const DEFAULT_ROWS: [&str; 5] = [
    "calendar,weather,battery,system,storage,network,month",
    "controls,rings,screentime,note,countdown,quote,reminders",
    "converter,recentfiles,recentplayed,yearprogress",
    "memories,photo,sun,moonphase",
    "tips,word",
];
const OLD_ROW4: &str = "converter,recentfiles,recentplayed,memories,photo,tips,word,yearprogress,sun,moonphase";

fn opt(key: &str) -> Option<String> {
    app().cfg.get_opt(key)
}
fn split(s: &str) -> Vec<String> {
    s.split(',').map(|v| v.trim().to_string()).filter(|v| !v.is_empty()).collect()
}
/// Write options and refresh the cache.
pub fn store(pairs: &[(String, String)]) {
    let a = app();
    for (k, v) in pairs {
        a.cfg.set_option(k, v);
    }
    a.cfg.reload();
}

pub fn on() -> bool {
    app().cfg.ob("island-stack", true)
}
pub fn requested_rows() -> usize {
    opt("island-rows").and_then(|v| v.parse::<usize>().ok()).map(|n| n.clamp(1, MAX_ROWS)).unwrap_or(1)
}
pub fn tile_scale() -> f32 {
    match opt("island-tile-size").as_deref() {
        Some("small") => 0.85,
        Some("large") => 1.12,
        _ => 1.0,
    }
}
/// The size a card is asked to draw: the setting where the card supports it, else Medium, else what it has.
pub fn tile_size(sizes: &[TileSize]) -> TileSize {
    let want = match opt("island-tile-size").as_deref() {
        Some("large") => TileSize::Large,
        _ => TileSize::Medium,
    };
    [want, TileSize::Medium].into_iter().find(|s| sizes.contains(s)).unwrap_or_else(|| sizes.first().copied().unwrap_or(TileSize::Medium))
}

fn saved_row(row: usize) -> Option<String> {
    opt(&format!("island-row{}", row + 1)).filter(|v| !(row == 3 && v == OLD_ROW4))
}
/// Cards of row 1..=5 (0-based); everything else is on row 0.
fn row_cards(row: usize) -> Vec<String> {
    if let Some(s) = saved_row(row) {
        return split(&s);
    }
    // a default list never takes back a card the user placed on another row
    let mut l = split(DEFAULT_ROWS[row - 1]);
    for other in (1..MAX_ROWS).filter(|&o| o != row) {
        if let Some(theirs) = saved_row(other) {
            let t = split(&theirs);
            l.retain(|c| !t.contains(c));
        }
    }
    l
}
pub fn assigned(id: &str) -> usize {
    (1..MAX_ROWS).rev().find(|&r| row_cards(r).iter().any(|c| c == id)).unwrap_or(0)
}
/// Where a card shows: cards of rows that are off or don't fit join the last row shown.
pub fn row_of(id: &str, count: usize) -> usize {
    if count < 2 { 0 } else { assigned(id).min(count - 1) }
}
pub fn set_row(id: &str, row: usize) {
    let mut pairs = vec![];
    for r in 1..MAX_ROWS {
        let mut l = row_cards(r);
        l.retain(|c| c != id);
        if r == row {
            l.push(id.to_string());
        }
        // "-" keeps an emptied row from taking its default list back
        pairs.push((format!("island-row{}", r + 1), if l.is_empty() { "-".into() } else { l.join(",") }));
    }
    store(&pairs);
}

fn off_list() -> Vec<String> {
    split(&opt("island-cards-off").unwrap_or_default())
}
pub fn shown(id: &str) -> bool {
    !off_list().iter().any(|c| c == id)
}
pub fn set_shown(id: &str, on: bool) {
    let mut off = off_list();
    off.retain(|c| c != id);
    if !on {
        off.push(id.to_string());
    }
    store(&[
        ("island-cards-off".into(), if off.is_empty() { "-".into() } else { off.join(",") }),
        (format!("island-card-{id}"), if on { "on".into() } else { "off".into() }),
    ]);
}

/// Saved cards first in saved order; the others keep their registration order after them.
pub fn sort_ids(ids: &mut [(usize, String)]) {
    let saved = split(&opt("island-card-order").unwrap_or_default());
    ids.sort_by_key(|(_, id)| saved.iter().position(|s| s == id).unwrap_or(usize::MAX));
}
/// The listed cards take, in their new order, the places they held among all cards; others (another row) stay put.
pub fn save_order(all_ids: &[String], order: &[String]) {
    let mut all: Vec<(usize, String)> = all_ids.iter().cloned().enumerate().collect();
    sort_ids(&mut all);
    let mut all: Vec<String> = all.into_iter().map(|p| p.1).collect();
    let mut k = 0;
    for slot in all.iter_mut() {
        if k < order.len() && order.contains(slot) {
            *slot = order[k].clone();
            k += 1;
        }
    }
    all.extend_from_slice(&order[k..]);
    let mut seen = std::collections::HashSet::new();
    all.retain(|c| seen.insert(c.clone()));
    store(&[("island-card-order".into(), all.join(","))]);
}
