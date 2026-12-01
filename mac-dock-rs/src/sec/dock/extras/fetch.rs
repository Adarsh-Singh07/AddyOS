//! C# IconFetcher.cs: macOS-style icons from macosicons.com for apps the pack does not cover. The network is off by
//! default (Settings switch "macosicons"), and it only runs when asked: at most 20 apps per run, remembers apps it
//! already looked up, and records each icon's author in icons\credits.txt.
use crate::util::*;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::Mutex;
use windows::Win32::UI::WindowsAndMessaging::*;

const SEARCH_URL: &str = "https://api.macosicons.com/api/v1/search";
const MAX_PER_RUN: usize = 20;
const MAX_ICON_BYTES: u64 = 6 * 1024 * 1024;

static RUNNING: AtomicBool = AtomicBool::new(false);
/// (added any icon, message) of the finished run
static RESULT: Mutex<Option<(bool, String)>> = Mutex::new(None);

/// Message box on its own thread, so the dock never waits for it.
fn message(text: String) {
    std::thread::spawn(move || unsafe {
        let (t, c) = (wide(&text), wide("macOS icons"));
        MessageBoxW(None, pw(&t), pw(&c), MB_OK | MB_ICONINFORMATION | MB_TOPMOST | MB_SETFOREGROUND);
    });
}

fn api_key() -> Option<String> {
    if let Ok(k) = std::env::var("MACOSICONS_API_KEY") {
        if !k.trim().is_empty() {
            return Some(k.trim().to_string());
        }
    }
    let k = crate::app().cfg.get_opt("macosicons-key").unwrap_or_default();
    let k = if k.is_empty() { crate::app().cfg.s.macosicons_key.clone() } else { k };
    if k.trim().is_empty() { None } else { Some(k.trim().to_string()) }
}

pub fn ask_key() {
    let a = crate::app();
    let cur = a.cfg.get_opt("macosicons-key").unwrap_or_default();
    if let Some(k) = crate::settings::prompt_text("macosicons.com", "API key (empty removes it)", &cur) {
        crate::app().cfg.set_option("macosicons-key", &format!("= {}", k.trim()));
        crate::app().cfg.reload();
    }
}

/// File name for an app's icon: invalid file name characters become '_'.
fn file_name(name: &str) -> String {
    name.trim().chars().map(|c| if c.is_control() || "<>:\"/\\|?*".contains(c) { '_' } else { c }).collect()
}

/// Apps in the dock that have no macOS icon yet.
fn apps_without_mac_icon() -> Vec<String> {
    let a = crate::app();
    a.dock
        .items
        .iter()
        .filter(|it| it.kind == crate::dock::Kind::App && !super::pwa::is_web_app(&it.target, &it.label) && crate::icons::pack_for(&a.icons, &a.cfg, &it.target, &it.label).is_none())
        .map(|it| it.label.clone())
        .collect()
}

/// "Find macOS icons for Dock apps...": looks up each name and saves the best match as icons\<name>.png.
pub fn find_icons() {
    if RUNNING.load(Ordering::SeqCst) {
        return;
    }
    let a = crate::app();
    if !a.cfg.ob("macosicons", false) {
        message("Downloads are switched off.\n\nTurn on \"Allow macosicons.com downloads\" in Settings > Appearance, then run this again.".into());
        return;
    }
    let Some(key) = api_key() else {
        message("macosicons.com needs a free API key before MacDock can look up icons.\n\n1. Sign in at macosicons.com/developers and copy your API key.\n2. Press \"Set the macosicons.com API key...\" in Settings > Appearance (or add  @macosicons-key = YOUR_KEY  to dock.txt).\n3. Run this command again.".into());
        return;
    };
    let dir = a.cfg.dir.join("icons");
    let _ = std::fs::create_dir_all(&dir);
    let checked: Vec<String> = std::fs::read_to_string(dir.join("_checked.txt")).unwrap_or_default().lines().map(|l| l.trim().to_lowercase()).collect();
    let mut seen = std::collections::HashSet::new();
    let todo: Vec<String> = apps_without_mac_icon()
        .into_iter()
        .filter(|n| !n.trim().is_empty() && seen.insert(n.to_lowercase()))
        .filter(|n| !dir.join(format!("{}.png", file_name(n))).exists() && !checked.contains(&n.to_lowercase()))
        .take(MAX_PER_RUN)
        .collect();
    if todo.is_empty() {
        message("Every app in the Dock already has an icon, or was looked up before.\n(Delete icons\\_checked.txt to search again.)".into());
        return;
    }
    RUNNING.store(true, Ordering::SeqCst);
    std::thread::spawn(move || {
        let (mut found, mut missing, mut error) = (vec![], vec![], None);
        for name in todo {
            match std::panic::catch_unwind(|| download(&key, &name, &dir)).unwrap_or_else(|_| Err("unexpected reply".into())) {
                Ok(true) => found.push(name),
                Ok(false) => missing.push(name),
                Err(e) => {
                    error = Some(e);
                    break;
                }
            }
        }
        // remember the misses so they are not looked up (and counted against the limit) again
        append(&dir.join("_checked.txt"), &missing);
        let mut text = if found.is_empty() { "No new icons were added.\n".to_string() } else { format!("Added icons for: {}.\n", found.join(", ")) };
        if !missing.is_empty() {
            text += &format!("No match on macosicons.com for: {}.\n", missing.join(", "));
        }
        if let Some(e) = error {
            text += &format!("\nStopped early: {}", e);
        }
        *RESULT.lock().unwrap() = Some((!found.is_empty(), text.trim().to_string()));
        super::post(super::MSG_FETCHED, 0, 0);
    });
}

/// UI thread: reload the icons and report.
pub fn finished() {
    RUNNING.store(false, Ordering::SeqCst);
    let Some((added, text)) = RESULT.lock().unwrap().take() else { return };
    if added {
        let a = crate::app();
        a.icons.scan_pack(&a.cfg.dir);
        crate::dock::icons_changed();
    }
    message(text);
}

fn append(file: &Path, lines: &[String]) {
    use std::io::Write;
    if let Ok(mut f) = std::fs::OpenOptions::new().create(true).append(true).open(file) {
        for l in lines {
            let _ = writeln!(f, "{}\r", l);
        }
    }
}

fn describe(e: ureq::Error) -> String {
    match e {
        ureq::Error::StatusCode(401) => "The API key was rejected.".into(),
        ureq::Error::StatusCode(429) => "The monthly request limit has been reached.".into(),
        e => e.to_string(),
    }
}

/// True if an icon was found and saved.
fn download(key: &str, name: &str, dir: &PathBuf) -> Result<bool, String> {
    let agent: ureq::Agent = ureq::Agent::config_builder().timeout_global(Some(std::time::Duration::from_secs(20))).build().into();
    let body = serde_json::json!({ "query": name }).to_string();
    let mut r = agent.post(SEARCH_URL).header("Content-Type", "application/json").header("x-api-key", key).header("User-Agent", "MacDock").send(body).map_err(describe)?;
    let text = r.body_mut().read_to_string().map_err(describe)?;
    let v: serde_json::Value = serde_json::from_str(&text).map_err(|e| e.to_string())?;
    let Some(hits) = v["hits"].as_array() else { return Ok(false) };
    // an app with exactly this name, otherwise one whose name contains (or is contained in) it
    let want = name.to_lowercase();
    let name_of = |h: &serde_json::Value| h["appName"].as_str().unwrap_or("").to_lowercase();
    let mut cands: Vec<&serde_json::Value> = hits.iter().filter(|h| name_of(h) == want).collect();
    if cands.is_empty() {
        cands = hits.iter().filter(|h| { let n = name_of(h); n.contains(&want) || (n.chars().count() > 2 && want.contains(&n)) }).collect();
    }
    // the style that fits macOS 27: Liquid Glass, light mode, official, most downloaded
    let flag = |h: &serde_json::Value, k: &str| h[k].as_bool() == Some(true);
    cands.retain(|h| h.get("lowResPngUrl").is_some());
    cands.sort_by_key(|h| std::cmp::Reverse((flag(h, "isLiquidGlass"), !flag(h, "isDarkMode"), flag(h, "isOfficial"), h["downloads"].as_i64().unwrap_or(0))));
    let Some(best) = cands.first() else { return Ok(false) };
    let url = best["lowResPngUrl"].as_str().unwrap_or("");
    if !url.to_ascii_lowercase().starts_with("https://") {
        return Ok(false);
    }
    let mut img = agent.get(url).header("User-Agent", "MacDock").call().map_err(describe)?;
    let png = img.body_mut().with_config().limit(MAX_ICON_BYTES + 1).read_to_vec().map_err(describe)?;
    // only real PNG images of a sensible size
    if png.len() <= 8 || png.len() as u64 > MAX_ICON_BYTES || png[..8] != [137, 80, 78, 71, 13, 10, 26, 10] {
        return Ok(false);
    }
    std::fs::write(dir.join(format!("{}.png", file_name(name))), &png).map_err(|e| e.to_string())?;
    let first = |keys: &[&str]| keys.iter().filter_map(|k| best[*k].as_str()).map(|s| s.trim()).find(|s| !s.is_empty()).map(|s| s.to_string());
    let credit = first(&["credit", "designedBy", "usersName"]).unwrap_or_else(|| "unknown".into());
    let credit_url = first(&["creditUrl", "designedByUrl"]).unwrap_or_default();
    append(&dir.join("credits.txt"), &[format!("{} | icon by {} | {} | macosicons.com", name, credit, credit_url)]);
    Ok(true)
}
