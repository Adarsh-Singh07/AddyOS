//! Lyrics from LRCLIB (https://lrclib.net, no key); port of C# Lyrics.cs. Only title, artist, album and duration
//! are sent, and only while the online switch is on (off by default). Answers are cached per track in
//! <data>\lyrics, in the same files as the C# dock.
use std::collections::{HashMap, HashSet};
use std::path::{Path, PathBuf};
use std::sync::{Arc, Mutex};
use std::time::{Duration, SystemTime};

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum Kind {
    Loading,
    Synced,
    Plain,
    None,
    Instrumental,
    Error,
}

pub struct Line {
    pub time: f64,
    pub text: String,
}

pub struct Lyrics {
    pub state: Kind,
    pub lines: Vec<Line>,
    at: SystemTime,
}
impl Lyrics {
    fn new(state: Kind, lines: Vec<Line>) -> Lyrics {
        Lyrics { state, lines, at: SystemTime::now() }
    }
    pub fn has(&self) -> bool {
        matches!(self.state, Kind::Synced | Kind::Plain)
    }
    /// The line sung at this position; None before the first.
    pub fn line_at(&self, seconds: f64) -> Option<usize> {
        self.lines.partition_point(|l| l.time <= seconds).checked_sub(1)
    }
}

const API: &str = "https://lrclib.net/api/";
const NONE_SECS: u64 = 3 * 86400;
const RETRY_SECS: u64 = 60;

#[derive(Default)]
struct Memory {
    map: HashMap<String, Arc<Lyrics>>,
    wanted: String,
}
static MEMORY: Mutex<Option<Memory>> = Mutex::new(None);

fn memory<T>(f: impl FnOnce(&mut Memory) -> T) -> T {
    let mut g = MEMORY.lock().unwrap_or_else(|e| e.into_inner());
    f(g.get_or_insert_with(Memory::default))
}

/// The track's lyrics (never blocks); a Loading entry while a worker looks them up.
pub fn for_track(title: &str, artist: &str, album: &str, dir: &Path) -> Arc<Lyrics> {
    let key = format!("{}\n{}\n{}", title, artist, album);
    memory(|m| {
        m.wanted = key.clone();
        if let Some(l) = m.map.get(&key) {
            let age = l.at.elapsed().map(|d| d.as_secs()).unwrap_or(0);
            if !(l.state == Kind::Error && age > RETRY_SECS) && !(l.state == Kind::None && age > NONE_SECS) {
                return l.clone();
            }
        }
        if m.map.len() > 40 {
            m.map.clear();
        }
        let l = Arc::new(Lyrics::new(Kind::Loading, vec![]));
        m.map.insert(key.clone(), l.clone());
        let (t, a, al, d) = (title.to_string(), artist.to_string(), album.to_string(), dir.join("lyrics"));
        std::thread::spawn(move || load(key, t, a, al, d));
        l
    })
}

fn load(key: String, title: String, artist: String, album: String, dir: PathBuf) {
    std::thread::sleep(Duration::from_millis(1500)); // the timeline often arrives after the title; skips are not looked up
    let stale = memory(|m| {
        if m.wanted != key {
            m.map.remove(&key);
            true
        } else {
            false
        }
    });
    if stale {
        return;
    }
    let duration = super::feed::timeline().map(|t| t.duration.round() as i64).unwrap_or(0);
    let name = format!("v2\n{}\n{}\n{}", title.to_lowercase(), artist.to_lowercase(), duration);
    let file = dir.join(format!("{}.txt", sha1_hex(name.as_bytes())));
    let result = read_cache(&file).unwrap_or_else(|| match fetch(&title, &artist, &album, duration) {
        Ok((kind, text)) => {
            let _ = std::fs::create_dir_all(&dir);
            if let Err(e) = std::fs::write(&file, format!("{}\n{}", kind, text)) {
                crate::util::log(&format!("Lyrics cache: {}", e));
            }
            let l = build(&kind, &text);
            crate::util::log(&format!("Lyrics: {:?} {} lines, {} s", l.state, l.lines.len(), duration));
            l
        }
        Err(e) => {
            crate::util::log(&format!("Lyrics: {}", e));
            Lyrics::new(Kind::Error, vec![])
        }
    });
    memory(|m| m.map.insert(key, Arc::new(result)));
}

// (kind: synced, plain, instrumental or none; text). Err when the service cannot be reached.
fn fetch(title: &str, artist: &str, album: &str, duration: i64) -> Result<(String, String), String> {
    let mut names: Vec<(String, String)> = vec![]; // track, artist ("" = any)
    let by = clean_artist(artist);
    let main = segments(title).swap_remove(0);
    match main.split_once(" - ") {
        None => add_name(&mut names, &main, &by),
        Some((before, after)) => {
            // Video titles read "Artist - Song" or "Song - Film", with the uploader as the artist.
            add_name(&mut names, &main, &by);
            add_name(&mut names, after, &clean_artist(before));
            add_name(&mut names, before, &by);
            add_name(&mut names, before, "");
            add_name(&mut names, after, "");
        }
    }
    if let Some(first) = names.first().map(|n| n.0.clone()) {
        add_name(&mut names, &first, "");
    }

    let config = ureq::Agent::config_builder().timeout_global(Some(Duration::from_secs(15))).http_status_as_error(false).user_agent("MacDock").build();
    let agent = ureq::Agent::new_with_config(config);
    let mut found = Finder::new(&format!("{} {} {}", title, artist, album), duration);
    let mut failed: Option<String> = None;
    if !names.is_empty() && !by.is_empty() && duration > 0 {
        let album_q = if album.is_empty() { String::new() } else { format!("&album_name={}", q(album)) };
        let url = format!("{}get?track_name={}&artist_name={}{}&duration={}", API, q(&names[0].0), q(&by), album_q, duration);
        match ask(&agent, &url) {
            Ok(Some(v)) if v.is_object() => found.offer(&v, &names[0].0),
            Ok(_) => {}
            Err(e) => failed = Some(e),
        }
    }
    for (track, who) in &names {
        if found.sure {
            break;
        }
        let who_q = if who.is_empty() { String::new() } else { format!("&artist_name={}", q(who)) };
        match ask(&agent, &format!("{}search?track_name={}{}", API, q(track), who_q)) {
            Ok(Some(serde_json::Value::Array(list))) => list.iter().for_each(|d| found.offer(d, track)),
            Ok(_) => {}
            Err(e) => failed = Some(e),
        }
    }
    match (found.result, failed) {
        (Some(r), _) => Ok(r),
        (None, Some(e)) => Err(e), // not "none": try again later
        (None, None) => Ok(("none".into(), String::new())),
    }
}

fn ask(agent: &ureq::Agent, url: &str) -> Result<Option<serde_json::Value>, String> {
    let mut r = agent.get(url).call().map_err(|e| e.to_string())?;
    let code = r.status().as_u16();
    if code == 404 || code == 400 {
        return Ok(None);
    }
    if !(200..300).contains(&code) {
        return Err(format!("HTTP {}", code));
    }
    let body = r.body_mut().with_config().limit(4 * 1024 * 1024).read_to_string().map_err(|e| e.to_string())?;
    serde_json::from_str(&body).map(Some).map_err(|e| e.to_string())
}

// The best answer so far. It must carry the song's name; one whose singer or film also shows up in what the player
// reports comes first, then timed lyrics of the same length, then the closest length.
struct Finder {
    result: Option<(String, String)>,
    sure: bool, // right singer or film, and timed: no need to ask further
    best: f64,
    context: HashSet<String>,
    duration: i64,
}
impl Finder {
    fn new(reported: &str, duration: i64) -> Finder {
        Finder { result: None, sure: false, best: f64::MAX, context: words(reported), duration }
    }
    fn offer(&mut self, d: &serde_json::Value, name: &str) {
        let s = |k: &str| d.get(k).and_then(|v| v.as_str()).unwrap_or("").to_string();
        let theirs = s("trackName");
        let (a, b) = (plain(&clean_name(&theirs)), plain(name));
        if b.is_empty() || !(a == b || a.starts_with(&format!("{} ", b)) || b.starts_with(&format!("{} ", a))) {
            return;
        }
        let len = d.get("duration").and_then(|v| v.as_f64()).filter(|_| self.duration > 0);
        let has_length = len.is_some();
        let off = len.map(|l| (l - self.duration as f64).abs()).unwrap_or(0.0);
        let song = words(name);
        let singer: HashSet<String> = words(&s("artistName")).difference(&song).cloned().collect();
        let film: HashSet<String> = words(&format!("{} {}", s("albumName"), theirs)).difference(&song).cloned().collect();
        let by_singer = !singer.is_disjoint(&self.context);
        let by_film = !film.is_disjoint(&self.context);
        // A video runs longer or shorter than the record, so a known singer or film allows more difference.
        if !(has_length && off <= 3.0) && !((by_singer || by_film) && off <= 60.0) {
            return;
        }
        let synced = s("syncedLyrics");
        let mut text = s("plainLyrics");
        let timed = !synced.is_empty() && has_length && off <= 3.0;
        if text.is_empty() {
            text = strip_tags(&synced);
        }
        let instrumental = d.get("instrumental").and_then(|v| v.as_bool()).unwrap_or(false);
        if !timed && text.is_empty() && !instrumental {
            return;
        }
        let score = if by_singer || by_film { 0.0 } else { 5000.0 }
            + if timed { 0.0 } else if !text.is_empty() { 1000.0 } else { 2000.0 }
            + off
            - if by_singer && by_film { 0.5 } else { 0.0 };
        if score >= self.best {
            return;
        }
        self.best = score;
        let kind = if timed { "synced" } else if !text.is_empty() { "plain" } else { "instrumental" };
        self.result = Some((kind.into(), if timed { synced } else { text }));
        self.sure = timed && (by_singer || by_film);
    }
}

fn add_name(list: &mut Vec<(String, String)>, track: &str, artist: &str) {
    let n = (clean_name(track), artist.to_string());
    if !n.0.is_empty() && !list.contains(&n) {
        list.push(n);
    }
}

fn q(s: &str) -> String {
    let mut out = String::new();
    for b in s.chars().take(200).collect::<String>().bytes() {
        if b.is_ascii_alphanumeric() || b"-_.~".contains(&b) {
            out.push(b as char);
        } else {
            out.push_str(&format!("%{:02X}", b));
        }
    }
    out
}

// "Song Official Video | Film | Singer": the parts between bars; the first names the song.
fn segments(title: &str) -> Vec<String> {
    let mut parts: Vec<String> = title.split(['|', '\u{FF5C}']).filter(|p| !clean_name(p).is_empty()).map(|p| p.trim().to_string()).collect();
    if parts.is_empty() {
        parts.push(title.to_string());
    }
    parts
}

fn is_noise(w: &str) -> bool {
    matches!(
        w,
        "official" | "video" | "audio" | "lyric" | "lyrics" | "lyrical" | "visualiser" | "visualizer" | "remaster" | "remastered" | "remix" | "hd" | "4k" | "mv" | "full" | "song" | "music" | "teaser" | "trailer" | "promo"
    )
}

fn word_char(c: char) -> bool {
    c.is_alphanumeric() || c == '_' || is_mark(c)
}
fn is_mark(c: char) -> bool {
    matches!(c as u32, 0x0300..=0x036F | 0x0900..=0x0963 | 0x0981..=0x0DFF)
}

// ASCII lower-casing keeps byte offsets identical to the original.
fn lower(s: &str) -> String {
    s.to_ascii_lowercase()
}

/// The song's own name: without bracketed tags, "feat." and trailing "Official Video" and the like.
fn clean_name(s: &str) -> String {
    let mut t = s.to_string();
    // 1. bracketed tags
    let mut from = 0;
    while let Some(i) = t[from..].find(['(', '[', '{']).map(|i| i + from) {
        let Some(j) = t[i + 1..].find([')', ']', '}']).map(|j| j + i + 1) else { break };
        let tagged = lower(&t[i + 1..j])
            .split(|c: char| !word_char(c))
            .any(|w| is_noise(w) || matches!(w, "from" | "feat" | "ft" | "featuring" | "version" | "edit" | "mix"));
        if tagged {
            let start = t[..i].trim_end().len();
            t.replace_range(start..j + 1, "");
            from = start;
        } else {
            from = i + 1;
        }
    }
    // 2. "feat. X" up to " - " or the end
    loop {
        let l = lower(&t);
        let mut cut = None;
        for key in ["feat.", "feat", "ft.", "featuring"] {
            let mut at = 0;
            while let Some(i) = l[at..].find(key).map(|i| i + at) {
                at = i + key.len();
                let before = l[..i].chars().next_back();
                let after = l[at..].chars().next();
                if before.is_some_and(|c| c.is_whitespace()) && after.is_some_and(|c| c.is_whitespace()) && cut.map_or(true, |(s, _)| i < s) {
                    cut = Some((i, at + 1));
                    break;
                }
            }
        }
        let Some((i, rest)) = cut else { break };
        let rest = rest.min(t.len());
        let end = (rest..t.len()).find(|&k| t.is_char_boundary(k) && t[k..].starts_with(" - ")).unwrap_or(t.len());
        let start = t[..i].trim_end().len();
        t.replace_range(start..end, "");
    }
    // 3. leading "Lyrical:" and the like
    {
        let l = lower(&t);
        let head = l.trim_start();
        for key in ["lyrical", "lyric video", "full video", "full song", "video", "audio"] {
            if let Some(r) = head.strip_prefix(key) {
                let r2 = r.trim_start();
                if r2.starts_with([':', '-']) {
                    let keep = r2[1..].trim_start().len();
                    t = t[t.len() - keep..].to_string();
                    break;
                }
            }
        }
    }
    // 4. a trailing tag that says video, audio, lyrics or official ("Love Song" keeps its name)
    {
        let l = lower(&t);
        let mut end = l.trim_end().len();
        let mut starts: Vec<(usize, bool)> = vec![]; // word start, key word seen from here to the end
        let mut key_seen = false;
        loop {
            let start = l[..end].char_indices().rev().take_while(|(_, c)| word_char(*c)).last().map(|(i, _)| i);
            let Some(start) = start else { break };
            let w = &l[start..end];
            if !is_noise(w) {
                break;
            }
            key_seen |= matches!(w, "official" | "video" | "audio" | "lyrical" | "lyrics" | "visualiser" | "visualizer");
            starts.push((start, key_seen));
            end = l[..start].trim_end().len();
        }
        // earliest word that has a separator before it and a key word after it
        for &(start, _) in starts.iter().rev() {
            let sep = l[..start].trim_end_matches(|c: char| c.is_whitespace() || c == '-' || c == ':').len();
            let rest_has_key = l[start..].split(|c: char| !word_char(c)).any(|w| matches!(w, "official" | "video" | "audio" | "lyrical" | "lyrics" | "visualiser" | "visualizer"));
            if sep < start && rest_has_key {
                t.truncate(sep);
                break;
            }
        }
    }
    t.trim_matches([' ', '-', ':', '"', '\'', '\u{2013}', '\u{2014}', '\u{201C}', '\u{201D}']).to_string()
}

fn clean_artist(s: &str) -> String {
    let t = s.trim_end();
    let l = lower(t);
    if let Some(r) = l.strip_suffix("topic") {
        if let Some(r2) = r.trim_end().strip_suffix('-') {
            return t[..r2.trim_end().len()].trim().to_string();
        }
    }
    if let Some(r) = l.strip_suffix("vevo") {
        return t[..r.len()].trim().to_string();
    }
    if let Some(r) = l.strip_suffix("official") {
        if r.ends_with(char::is_whitespace) {
            return t[..r.len()].trim().to_string();
        }
    }
    t.trim().to_string()
}

// Lower case words only; doubled letters count once ("Daagdi Chaawl" and "Dagdi Chawl" are one film).
fn plain(s: &str) -> String {
    let mut out = String::new();
    for c in s.to_lowercase().chars() {
        if c.is_alphanumeric() || is_mark(c) {
            if !(c.is_ascii_lowercase() && out.ends_with(c)) {
                out.push(c);
            }
        } else if !out.is_empty() && !out.ends_with(' ') {
            out.push(' ');
        }
    }
    out.trim().to_string()
}

// Words that say nothing about which song it is are left out.
fn words(s: &str) -> HashSet<String> {
    let common = plain("the and feat from with official video audio music song songs lyric lyrics lyrical movie film new latest hit hits original motion picture soundtrack single records series version full romantic marathi hindi punjabi tamil telugu english bollywood love");
    let common: HashSet<&str> = common.split(' ').collect();
    plain(s).split(' ').filter(|w| w.chars().count() >= 3 && !common.contains(w)).map(String::from).collect()
}

/// The cleaned song name, for the "none found" note.
pub fn name_of(title: &str) -> String {
    let n = clean_name(&segments(title)[0]);
    if n.is_empty() { title.to_string() } else { n }
}

// "[01:02.34]" at the start of `s`: (seconds, bytes used).
fn time_tag(s: &str) -> Option<(f64, usize)> {
    let t = s.trim_start();
    let skipped = s.len() - t.len();
    let body = t.strip_prefix('[')?;
    let end = body.find(']')?;
    let (min, sec) = body[..end].split_once(':')?;
    let digits = |x: &str, max: usize| !x.is_empty() && x.len() <= max && x.bytes().all(|b| b.is_ascii_digit());
    let sec = sec.replace(':', ".");
    let (whole, frac) = sec.split_once('.').map(|(a, b)| (a, Some(b))).unwrap_or((&sec, None));
    if !digits(min, 3) || !digits(whole, 2) || !frac.map_or(true, |f| digits(f, 3)) {
        return None;
    }
    Some((min.parse::<f64>().ok()? * 60.0 + sec.parse::<f64>().ok()?, skipped + end + 2))
}

fn strip_tags(lrc: &str) -> String {
    let mut out = String::new();
    let mut rest = lrc;
    while let Some(i) = rest.find('[') {
        out.push_str(&rest[..i]);
        let body = &rest[i + 1..];
        match body.find(']') {
            Some(j) if j > 0 && body[..j].bytes().all(|b| b.is_ascii_digit() || b == b':' || b == b'.') => {
                rest = body[j + 1..].strip_prefix(' ').unwrap_or(&body[j + 1..]);
            }
            _ => {
                out.push('[');
                rest = body;
            }
        }
    }
    out.push_str(rest);
    out
}

// One line may carry several time tags.
fn parse_lrc(lrc: &str) -> Vec<Line> {
    let mut list = vec![];
    for raw in lrc.split('\n') {
        let mut times = vec![];
        let mut at = 0;
        while let Some((t, n)) = time_tag(&raw[at..]) {
            times.push(t);
            at += n;
        }
        let text = raw[at..].trim();
        list.extend(times.into_iter().map(|time| Line { time, text: text.to_string() }));
    }
    list.sort_by(|a, b| a.time.total_cmp(&b.time));
    list
}

fn build(kind: &str, text: &str) -> Lyrics {
    if kind == "instrumental" {
        return Lyrics::new(Kind::Instrumental, vec![]);
    }
    if kind == "synced" {
        let timed = parse_lrc(text);
        if !timed.is_empty() {
            return Lyrics::new(Kind::Synced, timed);
        }
    }
    if kind == "plain" && !text.trim().is_empty() {
        let lines = text.trim().split('\n').map(|l| Line { time: 0.0, text: l.trim().to_string() }).collect();
        return Lyrics::new(Kind::Plain, lines);
    }
    Lyrics::new(Kind::None, vec![])
}

// First line: the kind; the rest: the lyrics.
fn read_cache(file: &Path) -> Option<Lyrics> {
    let all = std::fs::read_to_string(file).ok()?;
    let all = all.trim_start_matches('\u{feff}');
    let (kind, text) = all.split_once('\n').unwrap_or((all, ""));
    let written = std::fs::metadata(file).ok()?.modified().ok()?;
    if kind == "none" && written.elapsed().map(|d| d.as_secs() > NONE_SECS).unwrap_or(false) {
        return None;
    }
    let mut l = build(kind, text);
    if kind == "none" {
        l.at = written;
    }
    Some(l)
}

fn sha1_hex(data: &[u8]) -> String {
    let mut h: [u32; 5] = [0x67452301, 0xEFCDAB89, 0x98BADCFE, 0x10325476, 0xC3D2E1F0];
    let mut m = data.to_vec();
    m.push(0x80);
    while m.len() % 64 != 56 {
        m.push(0);
    }
    m.extend_from_slice(&((data.len() as u64) * 8).to_be_bytes());
    for block in m.chunks(64) {
        let mut w = [0u32; 80];
        for i in 0..80 {
            w[i] = if i < 16 {
                u32::from_be_bytes([block[i * 4], block[i * 4 + 1], block[i * 4 + 2], block[i * 4 + 3]])
            } else {
                (w[i - 3] ^ w[i - 8] ^ w[i - 14] ^ w[i - 16]).rotate_left(1)
            };
        }
        let [mut a, mut b, mut c, mut d, mut e] = h;
        for (i, &wi) in w.iter().enumerate() {
            let (f, k) = match i {
                0..=19 => ((b & c) | (!b & d), 0x5A827999u32),
                20..=39 => (b ^ c ^ d, 0x6ED9EBA1),
                40..=59 => ((b & c) | (b & d) | (c & d), 0x8F1BBCDC),
                _ => (b ^ c ^ d, 0xCA62C1D6),
            };
            let t = a.rotate_left(5).wrapping_add(f).wrapping_add(e).wrapping_add(k).wrapping_add(wi);
            e = d;
            d = c;
            c = b.rotate_left(30);
            b = a;
            a = t;
        }
        for (x, v) in h.iter_mut().zip([a, b, c, d, e]) {
            *x = x.wrapping_add(v);
        }
    }
    h.iter().map(|x| format!("{:08x}", x)).collect()
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn names_tags_hash() {
        assert_eq!(clean_name("Tum Hi Ho (From \"Aashiqui 2\")"), "Tum Hi Ho");
        assert_eq!(clean_name("Song Name - Official Music Video"), "Song Name");
        assert_eq!(clean_name("Love Song"), "Love Song");
        assert_eq!(clean_name("Lyrical: Sairat feat. Someone - Film"), "Sairat - Film");
        assert_eq!(clean_artist("Adele - Topic"), "Adele");
        assert_eq!(parse_lrc("[00:02.50][01:00] hi\n[ar:x]").len(), 2);
        assert_eq!(strip_tags("[00:01.00] a"), "a");
        assert_eq!(sha1_hex(b"abc"), "a9993e364706816aba3e25717850c26c9cd0d89d");
    }
}
