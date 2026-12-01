//! Rewrites a PDF smaller without turning pages into pictures, so text stays selectable (C# PdfRewrite.cs): metadata
//! and unused objects are dropped, identical resources merged, streams recompressed into object and xref streams, and
//! embedded JPEG / Flate pictures re-encoded when asked. Anything not understood is copied byte for byte.
use super::flate;
use super::imaging::Bmp;
use std::collections::{BTreeMap, HashMap, HashSet};

type Dict = BTreeMap<String, Obj>;
#[derive(Clone)]
enum Obj {
    Name(String),
    /// Numbers, strings, true / false / null, kept as written.
    Raw(Vec<u8>),
    Ref(u32),
    List(Vec<Obj>),
    Dict(Dict, Option<Vec<u8>>),
}
type R<T> = Result<T, String>;
fn damaged(what: &str) -> String {
    format!("Damaged PDF ({})", what)
}
fn find(hay: &[u8], from: usize, needle: &[u8]) -> Option<usize> {
    hay.get(from..)?.windows(needle.len()).position(|w| w == needle).map(|i| i + from)
}
fn space(c: u8) -> bool {
    matches!(c, 0 | 9 | 10 | 12 | 13 | 32)
}
fn delimiter(c: u8) -> bool {
    c <= b' ' || b"()<>[]{}/%".contains(&c)
}
pub fn paeth(a: i32, b: i32, c: i32) -> i32 {
    let q = a + b - c;
    let (pa, pb, pc) = ((q - a).abs(), (q - b).abs(), (q - c).abs());
    if pa <= pb && pa <= pc { a } else if pb <= pc { b } else { c }
}

struct Parser<'a> {
    s: &'a [u8],
    p: usize,
}
impl Parser<'_> {
    fn at(&self, i: usize) -> u8 {
        self.s.get(i).copied().unwrap_or(0)
    }
    fn skip(&mut self) {
        while self.p < self.s.len() {
            let c = self.s[self.p];
            if c == b'%' {
                while self.p < self.s.len() && self.s[self.p] != b'\n' && self.s[self.p] != b'\r' {
                    self.p += 1;
                }
            } else if space(c) {
                self.p += 1;
            } else {
                break;
            }
        }
    }
    /// depth -1: a bare token (no "n g R" lookahead).
    fn parse(&mut self, depth: i32) -> R<Obj> {
        if depth > 100 {
            return Err(damaged("nested too deeply"));
        }
        self.skip();
        if self.p >= self.s.len() {
            return Err(damaged("ends early"));
        }
        let (c, from) = (self.s[self.p], self.p);
        if c == b'<' && self.at(self.p + 1) == b'<' {
            self.p += 2;
            let mut d = Dict::new();
            loop {
                self.skip();
                if self.at(self.p) == b'>' && self.at(self.p + 1) == b'>' {
                    self.p += 2;
                    return Ok(Obj::Dict(d, None));
                }
                let Obj::Name(k) = self.parse(depth + 1)? else { return Err(damaged("bad dictionary")) };
                let v = self.parse(depth + 1)?;
                d.insert(k, v);
            }
        }
        if c == b'<' {
            let e = find(self.s, self.p, b">").ok_or_else(|| damaged("bad string"))?;
            self.p = e + 1;
            return Ok(Obj::Raw(self.s[from..self.p].to_vec()));
        }
        if c == b'(' {
            let mut open = 0;
            while self.p < self.s.len() {
                match self.s[self.p] {
                    b'\\' => self.p += 1,
                    b'(' => open += 1,
                    b')' => {
                        open -= 1;
                        if open == 0 {
                            self.p += 1;
                            return Ok(Obj::Raw(self.s[from..self.p].to_vec()));
                        }
                    }
                    _ => {}
                }
                self.p += 1;
            }
            return Err(damaged("bad string"));
        }
        if c == b'[' {
            self.p += 1;
            let mut l = vec![];
            loop {
                self.skip();
                if self.at(self.p) == b']' {
                    self.p += 1;
                    return Ok(Obj::List(l));
                }
                l.push(self.parse(depth + 1)?);
            }
        }
        if c == b'/' {
            self.p += 1;
            while self.p < self.s.len() && !delimiter(self.s[self.p]) {
                self.p += 1;
            }
            return Ok(Obj::Name(self.s[from + 1..self.p].iter().map(|&b| b as char).collect()));
        }
        while self.p < self.s.len() && !delimiter(self.s[self.p]) {
            self.p += 1;
        }
        if self.p == from {
            return Err(damaged("unexpected character"));
        }
        let word = &self.s[from..self.p];
        if depth >= 0 && word.iter().all(u8::is_ascii_digit) {
            if let Ok(n) = String::from_utf8_lossy(word).parse::<u32>() {
                let back = self.p;
                self.skip();
                let g = self.p;
                while self.at(self.p).is_ascii_digit() {
                    self.p += 1;
                }
                if self.p > g {
                    self.skip();
                    if self.at(self.p) == b'R' && (self.p + 1 >= self.s.len() || delimiter(self.s[self.p + 1])) {
                        self.p += 1;
                        return Ok(Obj::Ref(n));
                    }
                }
                self.p = back;
            }
        }
        Ok(Obj::Raw(word.to_vec()))
    }
}

/// Next "n g obj" (Some(n)) or "trailer" (None) at or after `at`: (number, end of the token).
fn next_head(s: &[u8], mut at: usize) -> Option<(Option<u32>, usize)> {
    while at < s.len() {
        let c = s[at];
        if c == b't' && s[at..].starts_with(b"trailer") && !(at > 0 && s[at - 1].is_ascii_alphabetic()) && !s.get(at + 7).map(u8::is_ascii_alphabetic).unwrap_or(false) {
            return Some((None, at + 7));
        }
        if c.is_ascii_digit() && !(at > 0 && s[at - 1].is_ascii_digit()) {
            let run = |mut i: usize, f: fn(u8) -> bool| {
                while i < s.len() && f(s[i]) {
                    i += 1;
                }
                i
            };
            let a = run(at, |c| c.is_ascii_digit());
            let b = run(a, space);
            let g = run(b, |c| c.is_ascii_digit());
            let h = run(g, space);
            if a - at <= 9 && b > a && g > b && g - b <= 5 && h > g && s[h..].starts_with(b"obj") && !s.get(h + 3).map(u8::is_ascii_alphabetic).unwrap_or(false) {
                let n = String::from_utf8_lossy(&s[at..a]).parse().ok()?;
                return Some((Some(n), h + 3));
            }
        }
        at += 1;
    }
    None
}

/// encode(picture, width, height, quality) returns a JPEG.
pub type Encode = dyn Fn(&Bmp, i32, i32, u32) -> R<Vec<u8>>;
struct Swap {
    data: Vec<u8>,
    w: i32,
    h: i32,
}

pub struct PdfRewrite {
    objs: BTreeMap<u32, Obj>,
    trailer: Dict,
    pub has_text: bool,
    /// Objects holding a picture that can be re-encoded.
    pictures: Vec<u32>,
}

impl PdfRewrite {
    pub fn open(file: &[u8]) -> R<PdfRewrite> {
        let mut r = PdfRewrite { objs: BTreeMap::new(), trailer: Dict::new(), has_text: false, pictures: vec![] };
        let mut at = 0;
        while let Some((num, end)) = next_head(file, at) {
            let mut ps = Parser { s: file, p: end };
            let Some(num) = num else {
                if let Obj::Dict(t, _) = ps.parse(0)? {
                    r.take_trailer(&t);
                }
                at = ps.p;
                continue;
            };
            let mut o = ps.parse(0)?;
            ps.skip();
            if let Obj::Dict(d, stream) = &mut o {
                if file[ps.p.min(file.len())..].starts_with(b"stream") {
                    ps.p += 6;
                    if ps.at(ps.p) == b'\r' {
                        ps.p += 1;
                    }
                    if ps.at(ps.p) == b'\n' {
                        ps.p += 1;
                    }
                    let len = stream_length(file, d, ps.p)?;
                    *stream = Some(file[ps.p..ps.p + len].to_vec());
                    ps.p += len;
                    let e = find(file, ps.p, b"endstream").ok_or_else(|| damaged("a stream has no end"))?;
                    ps.p = e + 9;
                }
            }
            at = ps.p;
            if let Obj::Dict(d, stream) = &o {
                match r.name(d, "Type").as_deref() {
                    Some("XRef") => {
                        r.take_trailer(d);
                        continue;
                    }
                    Some("ObjStm") => {
                        r.expand(d, stream.as_deref().unwrap_or(&[]))?;
                        continue;
                    }
                    _ => {}
                }
            }
            r.objs.insert(num, o); // a later definition (incremental save) replaces an earlier one
        }
        if r.trailer.contains_key("Encrypt") {
            return Err("This PDF is password-protected or locked, so it can't be rewritten".into());
        }
        let ok = matches!(r.get(&r.trailer, "Root"), Some(Obj::Dict(root, _)) if matches!(r.get(root, "Pages"), Some(Obj::Dict(..))));
        if !ok {
            return Err("Can't read this PDF's structure".into());
        }
        Ok(r)
    }
    fn take_trailer(&mut self, t: &Dict) {
        for k in ["Root", "Encrypt", "ID"] {
            if let Some(v) = t.get(k) {
                self.trailer.insert(k.into(), v.clone());
            }
        }
    }
    fn expand(&mut self, d: &Dict, stream: &[u8]) -> R<()> {
        let data = self.decode(d, stream).ok_or("This PDF uses a compression that can't be rewritten")?;
        let (n, first) = (self.int(d, "N").max(0) as usize, self.int(d, "First").max(0) as usize);
        let mut ps = Parser { s: &data, p: 0 };
        let mut index = vec![];
        for _ in 0..n {
            let mut num = || -> R<usize> {
                match ps.parse(-1)? {
                    Obj::Raw(v) => String::from_utf8_lossy(&v).parse().map_err(|_| damaged("bad object stream")),
                    _ => Err(damaged("bad object stream")),
                }
            };
            index.push((num()? as u32, num()?));
        }
        for (num, at) in index {
            ps.p = first + at;
            let o = ps.parse(0)?;
            self.objs.insert(num, o);
        }
        Ok(())
    }

    // ---------- helpers ----------

    fn resolve<'a>(&'a self, mut o: &'a Obj) -> Option<&'a Obj> {
        for _ in 0..32 {
            match o {
                Obj::Ref(n) => o = self.objs.get(n)?,
                _ => return Some(o),
            }
        }
        None
    }
    fn get<'a>(&'a self, d: &'a Dict, k: &str) -> Option<&'a Obj> {
        d.get(k).and_then(|o| self.resolve(o))
    }
    fn name(&self, d: &Dict, k: &str) -> Option<String> {
        match self.get(d, k) {
            Some(Obj::Name(n)) => Some(n.clone()),
            _ => None,
        }
    }
    fn int(&self, d: &Dict, k: &str) -> i64 {
        match self.get(d, k) {
            Some(Obj::Raw(v)) => String::from_utf8_lossy(v).parse::<f64>().map(|v| v as i64).unwrap_or(0),
            _ => 0,
        }
    }
    fn filters(&self, d: &Dict) -> Vec<String> {
        match self.get(d, "Filter") {
            Some(Obj::Name(n)) => vec![n.clone()],
            Some(Obj::List(l)) => l.iter().map(|x| match self.resolve(x) { Some(Obj::Name(n)) => n.clone(), _ => "?".into() }).collect(),
            _ => vec![],
        }
    }
    fn parms<'a>(&'a self, d: &'a Dict) -> Option<&'a Dict> {
        let mut o = self.get(d, "DecodeParms");
        if let Some(Obj::List(l)) = o {
            o = l.first().and_then(|x| self.resolve(x));
        }
        match o {
            Some(Obj::Dict(p, _)) => Some(p),
            _ => None,
        }
    }
    /// The stream's bytes when it is plain or a single Flate filter (with or without a PNG predictor).
    fn decode(&self, d: &Dict, stream: &[u8]) -> Option<Vec<u8>> {
        let f = self.filters(d);
        if f.is_empty() {
            return Some(stream.to_vec());
        }
        if f.len() != 1 || (f[0] != "FlateDecode" && f[0] != "Fl") {
            return None;
        }
        let data = flate::zlib_unpack(stream)?;
        let parms = self.parms(d);
        let predictor = parms.map(|p| self.int(p, "Predictor").max(1)).unwrap_or(1);
        if predictor == 1 {
            return Some(data);
        }
        if predictor < 10 {
            return None;
        }
        let p = parms?;
        let colors = self.int(p, "Colors").clamp(1, 32) as usize;
        let bits = match self.int(p, "BitsPerComponent") {
            0 => 8,
            b => b.clamp(1, 32) as usize,
        };
        let columns = self.int(p, "Columns").clamp(1, 1 << 24) as usize;
        let bpp = (colors * bits / 8).max(1);
        let row = (colors * bits * columns + 7) / 8;
        let rows = data.len() / (row + 1);
        let mut o = vec![0u8; rows * row];
        for y in 0..rows {
            let kind = data[y * (row + 1)];
            for x in 0..row {
                let a = if x >= bpp { o[y * row + x - bpp] as i32 } else { 0 };
                let b = if y > 0 { o[(y - 1) * row + x] as i32 } else { 0 };
                let c = if x >= bpp && y > 0 { o[(y - 1) * row + x - bpp] as i32 } else { 0 };
                let add = match kind {
                    1 => a,
                    2 => b,
                    3 => (a + b) / 2,
                    4 => paeth(a, b, c),
                    _ => 0,
                };
                o[y * row + x] = (data[y * (row + 1) + 1 + x] as i32 + add) as u8;
            }
        }
        Some(o)
    }

    // ---------- clean up ----------

    /// Metadata, unused objects, recompression, duplicate resources; finds text and re-encodable pictures.
    pub fn clean(&mut self) {
        for o in self.objs.values_mut() {
            if let Obj::Dict(d, s) = o {
                for k in ["Metadata", "PieceInfo", "Thumb", "LastModified"] {
                    d.remove(k);
                }
                if s.is_some() {
                    d.remove("Length");
                }
            }
        }
        // reachable from the root
        let mut seen = HashSet::new();
        let mut todo = vec![];
        if let Some(root) = self.trailer.get("Root") {
            refs(root, &mut todo);
        }
        while let Some(n) = todo.pop() {
            if let Some(o) = self.objs.get(&n) {
                if seen.insert(n) {
                    refs(o, &mut todo);
                }
            }
        }
        self.objs.retain(|n, _| seen.contains(n));
        self.has_text = self.find_text();
        let keys: Vec<u32> = self.objs.keys().copied().collect();
        for n in keys {
            let Some(Obj::Dict(d, Some(stream))) = self.objs.get(&n) else { continue };
            let f = self.filters(d);
            let new = if f.is_empty() {
                let z = flate::zlib_pack(stream);
                (z.len() + 20 < stream.len()).then_some((z, true))
            } else if f.len() == 1 && f[0] == "FlateDecode" && self.parms(d).is_none() {
                self.decode(d, stream).map(|raw| flate::zlib_pack(&raw)).filter(|z| z.len() < stream.len()).map(|z| (z, false))
            } else {
                None
            };
            if let (Some((z, add)), Some(Obj::Dict(d, s))) = (new, self.objs.get_mut(&n)) {
                *s = Some(z);
                if add {
                    d.insert("Filter".into(), Obj::Name("FlateDecode".into()));
                    d.remove("DecodeParms");
                }
            }
        }
        self.merge();
        let mut masks = HashSet::new();
        for o in self.objs.values() {
            if let Obj::Dict(d, _) = o {
                for k in ["SMask", "Mask"] {
                    if let Some(Obj::Ref(n)) = d.get(k) {
                        masks.insert(*n);
                    }
                }
            }
        }
        self.pictures = self.objs.iter().filter(|(n, o)| matches!(o, Obj::Dict(d, Some(s)) if !masks.contains(*n) && self.reencodable(d, s))).map(|(n, _)| *n).collect();
    }

    /// Identical streams and font / graphics-state dictionaries become one object. Pages and the like are left alone.
    fn merge(&mut self) {
        for _ in 0..6 {
            let mut first: HashMap<Vec<u8>, u32> = HashMap::new();
            let mut swap: HashMap<u32, u32> = HashMap::new();
            for (&n, o) in &self.objs {
                let Obj::Dict(d, stream) = o else { continue };
                let t = self.name(d, "Type");
                if stream.is_none() && !matches!(t.as_deref(), Some("Font" | "FontDescriptor" | "ExtGState" | "Encoding")) {
                    continue;
                }
                let mut key = vec![];
                write(&mut key, o, None);
                if let Some(s) = stream {
                    key.extend(s);
                }
                match first.get(&key) {
                    Some(&same) => {
                        swap.insert(n, same);
                    }
                    None => {
                        first.insert(key, n);
                    }
                }
            }
            if swap.is_empty() {
                break;
            }
            for n in swap.keys() {
                self.objs.remove(n);
            }
            for o in self.objs.values_mut() {
                retarget(o, &swap);
            }
        }
    }

    /// True when any page or form draws text (also true when a content stream can't be read: assume the worst).
    fn find_text(&self) -> bool {
        let mut content: Vec<(&Dict, &[u8])> = vec![];
        for o in self.objs.values() {
            let Obj::Dict(d, s) = o else { continue };
            if let Some(s) = s {
                if self.name(d, "Subtype").as_deref() == Some("Form") {
                    content.push((d, s));
                }
            }
            if self.name(d, "Type").as_deref() != Some("Page") {
                continue;
            }
            let Some(c) = d.get("Contents") else { continue };
            let list: Vec<&Obj> = match self.resolve(c) {
                Some(Obj::List(l)) => l.iter().collect(),
                _ => vec![c],
            };
            for x in list {
                if let Some(Obj::Dict(d, Some(s))) = self.resolve(x) {
                    content.push((d, s));
                }
            }
        }
        content.into_iter().any(|(d, s)| match self.decode(d, s) {
            None => true,
            Some(raw) => shows_text(&raw),
        })
    }

    // ---------- pictures ----------

    fn channels(&self, d: &Dict) -> usize {
        match self.get(d, "ColorSpace") {
            Some(Obj::Name(n)) => match n.as_str() {
                "DeviceRGB" => 3,
                "DeviceGray" => 1,
                _ => 0,
            },
            Some(Obj::List(l)) if l.len() >= 2 => match (self.resolve(&l[0]), self.resolve(&l[1])) {
                (Some(Obj::Name(k)), Some(Obj::Dict(icc, _))) if k == "ICCBased" => match self.int(icc, "N") {
                    c @ (1 | 3) => c as usize,
                    _ => 0,
                },
                _ => 0,
            },
            _ => 0,
        }
    }
    fn reencodable(&self, d: &Dict, s: &[u8]) -> bool {
        if self.name(d, "Subtype").as_deref() != Some("Image") || self.int(d, "BitsPerComponent") != 8 || d.contains_key("ImageMask") || d.contains_key("Decode") {
            return false;
        }
        if matches!(self.get(d, "Mask"), Some(Obj::List(_))) {
            return false; // colour-key masking needs exact sample values
        }
        let (w, h) = (self.int(d, "Width"), self.int(d, "Height"));
        if self.channels(d) == 0 || s.len() < 4096 || w < 16 || h < 16 || w.saturating_mul(h) > 80_000_000 {
            return false;
        }
        let f = self.filters(d);
        f.len() == 1 && (f[0] == "DCTDecode" || f[0] == "FlateDecode")
    }
    fn picture(&self, d: &Dict, s: &[u8]) -> Option<Bmp> {
        if self.filters(d)[0] == "DCTDecode" {
            return Bmp::decode(s, false).ok().map(|mut v| v.remove(0));
        }
        let raw = self.decode(d, s)?;
        let (w, h, n) = (self.int(d, "Width") as i32, self.int(d, "Height") as i32, self.channels(d));
        if (raw.len() as u64) < w as u64 * h as u64 * n as u64 {
            return None;
        }
        Bmp::from_samples(w, h, n, &raw).ok()
    }
    fn stream(&self, n: u32) -> (&Dict, &[u8]) {
        match &self.objs[&n] {
            Obj::Dict(d, Some(s)) => (d, s),
            _ => unreachable!("pictures are streams"),
        }
    }
    /// Bytes used by all re-encodable pictures at this quality and scale; `swaps` holds the ones that got smaller.
    fn attempt(&self, scale: f64, q: u32, encode: &Encode, swaps: &mut HashMap<u32, Swap>) -> usize {
        let mut total = 0;
        swaps.clear();
        for &n in &self.pictures {
            let (d, s) = self.stream(n);
            let made = self.picture(d, s).and_then(|b| {
                let (bw, bh) = b.size();
                let (w, h) = (((bw as f64 * scale).round() as i32).max(1), ((bh as f64 * scale).round() as i32).max(1));
                match encode(&b, w, h, q) {
                    Ok(j) if j.len() < s.len() => Some(Swap { data: j, w, h }),
                    Ok(_) => None,
                    Err(e) => {
                        crate::util::log(&format!("pdf picture kept as is: {}", e));
                        None
                    }
                }
            });
            total += made.as_ref().map(|m| m.data.len()).unwrap_or(s.len());
            if let Some(m) = made {
                swaps.insert(n, m);
            }
        }
        total
    }
    /// The smallest-loss version no larger than `limit`: (bytes, quality, scale); quality 0 = no picture was touched.
    pub fn fit(&self, limit: usize, encode: &Encode) -> R<Option<(Vec<u8>, u32, f64)>> {
        let plain = self.save(&HashMap::new());
        if plain.len() <= limit {
            return Ok(Some((plain, 0, 1.0)));
        }
        if self.pictures.is_empty() {
            return Ok(None);
        }
        let rest = plain.len().saturating_sub(self.pictures.iter().map(|&n| self.stream(n).1.len()).sum());
        let mut swaps = HashMap::new();
        let mut fits = |k: f64, q: u32, sw: &mut HashMap<u32, Swap>| rest + self.attempt(k, q, encode, sw) <= limit;
        let (quality, scale);
        if fits(1.0, 60, &mut swaps) {
            let (mut lo, mut hi) = (60, 100);
            while lo < hi {
                let mid = (lo + hi + 1) / 2;
                if fits(1.0, mid, &mut swaps) {
                    lo = mid;
                } else {
                    hi = mid - 1;
                }
            }
            (quality, scale) = (lo, 1.0);
        } else if fits(0.35, 60, &mut swaps) {
            let (mut lo, mut hi) = (0.35, 1.0);
            for _ in 0..7 {
                let mid = (lo + hi) / 2.0;
                if fits(mid, 60, &mut swaps) {
                    lo = mid;
                } else {
                    hi = mid;
                }
            }
            (quality, scale) = (60, lo);
        } else if fits(0.35, 30, &mut swaps) {
            (quality, scale) = (30, 0.35);
        } else {
            return Ok(None);
        }
        if !fits(scale, quality, &mut swaps) {
            return Ok(None);
        }
        let out = self.save(&swaps);
        Ok((out.len() <= limit).then_some((out, quality, scale)))
    }

    // ---------- writing ----------

    /// PDF 1.7 with objects packed into object streams and a compressed cross-reference stream.
    fn save(&self, swaps: &HashMap<u32, Swap>) -> Vec<u8> {
        let order: Vec<u32> = self.objs.keys().copied().collect();
        let map: HashMap<u32, u32> = order.iter().enumerate().map(|(i, &n)| (n, i as u32 + 1)).collect();
        let mut entries: BTreeMap<u32, (u8, u64, u16)> = BTreeMap::new();
        let mut o: Vec<u8> = b"%PDF-1.7\n%\xE2\xE3\xCF\xD3\n".to_vec();
        let mut packed = vec![];
        for &old in &order {
            let Obj::Dict(d, Some(stream)) = &self.objs[&old] else {
                packed.push(old);
                continue;
            };
            let mut head = d.clone();
            let mut data: &[u8] = stream;
            if let Some(sw) = swaps.get(&old) {
                data = &sw.data;
                head.insert("Filter".into(), Obj::Name("DCTDecode".into()));
                head.remove("DecodeParms");
                head.insert("Width".into(), Obj::Raw(sw.w.to_string().into_bytes()));
                head.insert("Height".into(), Obj::Raw(sw.h.to_string().into_bytes()));
                if self.channels(d) == 1 {
                    head.insert("ColorSpace".into(), Obj::Name("DeviceRGB".into())); // the encoder writes three channels
                }
            }
            head.insert("Length".into(), Obj::Raw(data.len().to_string().into_bytes()));
            entries.insert(map[&old], (1, o.len() as u64, 0));
            o.extend(format!("{} 0 obj\n", map[&old]).bytes());
            write(&mut o, &Obj::Dict(head, None), Some(&map));
            o.extend(b"\nstream\n");
            o.extend(data);
            o.extend(b"\nendstream\nendobj\n");
        }
        let mut next = order.len() as u32 + 1;
        for chunk in packed.chunks(200) {
            let (mut index, mut body) = (String::new(), vec![]);
            let number = next;
            next += 1;
            for (i, old) in chunk.iter().enumerate() {
                index += &format!("{} {} ", map[old], body.len());
                entries.insert(map[old], (2, number as u64, i as u16));
                write(&mut body, &self.objs[old], Some(&map));
                body.push(b'\n');
            }
            let first = index.len();
            let mut all = index.into_bytes();
            all.extend(body);
            let z = flate::zlib_pack(&all);
            entries.insert(number, (1, o.len() as u64, 0));
            o.extend(format!("{} 0 obj\n<</Type /ObjStm /N {} /First {} /Filter /FlateDecode /Length {}>>\nstream\n", number, chunk.len(), first, z.len()).bytes());
            o.extend(z);
            o.extend(b"\nendstream\nendobj\n");
        }
        let me = next;
        let xref = o.len() as u64;
        entries.insert(me, (1, xref, 0));
        let mut table = vec![];
        for n in 0..=me {
            let e = entries.get(&n).copied().unwrap_or((0, 0, 65535));
            table.push(e.0);
            table.extend((e.1 as u32).to_be_bytes());
            table.extend(e.2.to_be_bytes());
        }
        let tz = flate::zlib_pack(&table);
        o.extend(format!("{} 0 obj\n<</Type /XRef /Size {} /W [1 4 2] /Root ", me, me + 1).bytes());
        write(&mut o, &self.trailer["Root"], Some(&map));
        if let Some(id) = self.trailer.get("ID") {
            o.extend(b"/ID ");
            write(&mut o, id, Some(&map));
        }
        o.extend(format!("/Filter /FlateDecode /Length {}>>\nstream\n", tz.len()).bytes());
        o.extend(tz);
        o.extend(format!("\nendstream\nendobj\nstartxref\n{}\n%%EOF\n", xref).bytes());
        o
    }
}

fn stream_length(s: &[u8], d: &Dict, start: usize) -> R<usize> {
    let number = |v: &[u8]| String::from_utf8_lossy(v).parse::<usize>().ok();
    let n = match d.get("Length") {
        Some(Obj::Raw(v)) => number(v),
        Some(Obj::Ref(r)) => {
            // the last "r g obj <number>" in the file
            let (mut at, mut found) = (0, None);
            while let Some((num, end)) = next_head(s, at) {
                if num == Some(*r) {
                    let mut ps = Parser { s, p: end };
                    if let Ok(Obj::Raw(v)) = ps.parse(-1) {
                        found = number(&v).or(found);
                    }
                }
                at = end;
            }
            found
        }
        _ => None,
    };
    if let Some(n) = n {
        if start.checked_add(n).map(|e| e <= s.len()).unwrap_or(false) {
            let mut q = start + n;
            while q < s.len() && q < start + n + 4 && s[q] <= b' ' {
                q += 1;
            }
            if s[q..].starts_with(b"endstream") {
                return Ok(n);
            }
        }
    }
    let mut end = find(s, start, b"endstream").ok_or_else(|| damaged("a stream has no end"))?;
    if end > start && s[end - 1] == b'\n' {
        end -= 1;
    }
    if end > start && s[end - 1] == b'\r' {
        end -= 1;
    }
    Ok(end - start)
}

/// `)`, `>` or `]`, optional space, then Tj, TJ, ' or " not followed by a letter.
fn shows_text(s: &[u8]) -> bool {
    (0..s.len()).any(|i| {
        if !matches!(s[i], b')' | b'>' | b']') {
            return false;
        }
        let mut p = i + 1;
        while p < s.len() && s[p].is_ascii_whitespace() {
            p += 1;
        }
        let n = if s[p..].starts_with(b"Tj") || s[p..].starts_with(b"TJ") { 2 } else if matches!(s.get(p), Some(b'\'' | b'"')) { 1 } else { return false };
        !s.get(p + n).map(u8::is_ascii_alphabetic).unwrap_or(false)
    })
}

fn refs(o: &Obj, out: &mut Vec<u32>) {
    match o {
        Obj::Ref(n) => out.push(*n),
        Obj::List(l) => l.iter().for_each(|x| refs(x, out)),
        Obj::Dict(d, _) => d.values().for_each(|x| refs(x, out)),
        _ => {}
    }
}
fn retarget(o: &mut Obj, swap: &HashMap<u32, u32>) {
    match o {
        Obj::Ref(n) => {
            if let Some(&to) = swap.get(n) {
                *n = to;
            }
        }
        Obj::List(l) => l.iter_mut().for_each(|x| retarget(x, swap)),
        Obj::Dict(d, _) => d.values_mut().for_each(|x| retarget(x, swap)),
        _ => {}
    }
}
fn write(o: &mut Vec<u8>, v: &Obj, map: Option<&HashMap<u32, u32>>) {
    let latin = |o: &mut Vec<u8>, s: &str| o.extend(s.chars().map(|c| c as u8));
    match v {
        Obj::Dict(d, _) => {
            o.extend(b"<<");
            for (k, x) in d {
                o.push(b'/');
                latin(o, k);
                o.push(b' ');
                write(o, x, map);
            }
            o.extend(b">>");
        }
        Obj::List(l) => {
            o.push(b'[');
            for x in l {
                write(o, x, map);
                o.push(b' ');
            }
            o.push(b']');
        }
        Obj::Name(n) => {
            o.push(b'/');
            latin(o, n);
            o.push(b' ');
        }
        Obj::Raw(r) => {
            o.extend(r);
            o.push(b' ');
        }
        Obj::Ref(n) => match map {
            Some(m) => match m.get(n) {
                Some(to) => o.extend(format!("{} 0 R ", to).bytes()),
                None => o.extend(b"null "), // a reference to nothing
            },
            None => o.extend(format!("{} 0 R ", n).bytes()),
        },
    }
}
