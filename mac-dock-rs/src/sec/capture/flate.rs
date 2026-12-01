//! Deflate / inflate, zlib, CRC32 and a minimal zip writer (C# DeflateStream / ZipArchive stand-ins).

const LBASE: [u16; 29] = [3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258];
const LEXT: [u8; 29] = [0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0];
const DBASE: [u16; 30] = [1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097, 6145, 8193, 12289, 16385, 24577];
const DEXT: [u8; 30] = [0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13];
const ORDER: [usize; 19] = [16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15];

struct Bits {
    out: Vec<u8>,
    acc: u64,
    n: u32,
}
impl Bits {
    fn put(&mut self, v: u32, n: u32) {
        self.acc |= (v as u64) << self.n;
        self.n += n;
        while self.n >= 8 {
            self.out.push(self.acc as u8);
            self.acc >>= 8;
            self.n -= 8;
        }
    }
    fn finish(mut self) -> Vec<u8> {
        if self.n > 0 {
            self.out.push(self.acc as u8);
        }
        self.out
    }
}

/// Huffman code lengths no longer than `max` (frequencies are flattened until they fit).
fn lengths(freq: &[u32], max: u8) -> Vec<u8> {
    use std::cmp::Reverse;
    let mut f: Vec<u64> = freq.iter().map(|&v| v as u64).collect();
    // at least two symbols, so every code is complete
    let mut used = f.iter().filter(|&&v| v > 0).count();
    for i in 0..f.len() {
        if used >= 2 {
            break;
        }
        if f[i] == 0 {
            f[i] = 1;
            used += 1;
        }
    }
    loop {
        let mut heap = std::collections::BinaryHeap::new();
        let mut parent: Vec<usize> = vec![0; f.len()];
        for (i, &v) in f.iter().enumerate() {
            if v > 0 {
                heap.push(Reverse((v, i)));
            }
        }
        while heap.len() > 1 {
            let Reverse((a, i)) = heap.pop().unwrap();
            let Reverse((b, j)) = heap.pop().unwrap();
            let node = parent.len();
            parent.push(0);
            parent[i] = node;
            parent[j] = node;
            heap.push(Reverse((a + b, node)));
        }
        let mut len = vec![0u8; f.len()];
        let mut ok = true;
        for i in 0..f.len() {
            if f[i] == 0 {
                continue;
            }
            let (mut k, mut d) = (i, 0u32);
            while parent[k] != 0 {
                k = parent[k];
                d += 1;
            }
            if d > max as u32 {
                ok = false;
                break;
            }
            len[i] = d as u8;
        }
        if ok {
            return len;
        }
        for v in f.iter_mut() {
            if *v > 0 {
                *v = (*v >> 1) | 1;
            }
        }
    }
}

/// Canonical codes, already bit-reversed for writing.
fn codes(len: &[u8]) -> Vec<u32> {
    let mut count = [0u32; 16];
    for &l in len {
        count[l as usize] += 1;
    }
    count[0] = 0;
    let mut next = [0u32; 16];
    let mut c = 0;
    for b in 1..16 {
        c = (c + count[b - 1]) << 1;
        next[b] = c;
    }
    len.iter()
        .map(|&l| {
            if l == 0 {
                return 0;
            }
            let v = next[l as usize];
            next[l as usize] += 1;
            v.reverse_bits() >> (32 - l as u32)
        })
        .collect()
}

fn lsym(len: usize) -> usize {
    LBASE.iter().rposition(|&b| b as usize <= len).unwrap()
}
fn dsym(d: usize) -> usize {
    DBASE.iter().rposition(|&b| b as usize <= d).unwrap()
}

/// Raw deflate: LZ77 with hash chains, one dynamic-Huffman block per 64K tokens.
pub fn deflate(data: &[u8]) -> Vec<u8> {
    let mut w = Bits { out: Vec::with_capacity(data.len() / 3 + 64), acc: 0, n: 0 };
    let mut head = vec![usize::MAX; 1 << 15];
    let mut prev = vec![usize::MAX; 1 << 15];
    let hash = |i: usize| ((data[i] as usize) << 10 ^ (data[i + 1] as usize) << 5 ^ data[i + 2] as usize) & 0x7FFF;
    let mut i = 0;
    loop {
        let mut toks: Vec<(u16, u16)> = Vec::with_capacity(65536); // (literal, 0) or (length, distance)
        while i < data.len() && toks.len() < 65536 {
            let (mut best, mut dist) = (0usize, 0usize);
            if i + 2 < data.len() {
                let h = hash(i);
                let mut j = head[h];
                let max = (data.len() - i).min(258);
                let mut tries = 96;
                while j != usize::MAX && i - j <= 32768 && tries > 0 {
                    if data[j + best.min(max - 1)] == data[i + best.min(max - 1)] {
                        let mut n = 0;
                        while n < max && data[j + n] == data[i + n] {
                            n += 1;
                        }
                        if n > best {
                            best = n;
                            dist = i - j;
                            if n == max {
                                break;
                            }
                        }
                    }
                    let p = prev[j & 0x7FFF];
                    if p >= j {
                        break;
                    }
                    j = p;
                    tries -= 1;
                }
                prev[i & 0x7FFF] = head[h];
                head[h] = i;
            }
            if best >= 3 {
                toks.push((best as u16, dist as u16));
                for k in i + 1..i + best {
                    if k + 2 < data.len() {
                        let h = hash(k);
                        prev[k & 0x7FFF] = head[h];
                        head[h] = k;
                    }
                }
                i += best;
            } else {
                toks.push((data[i] as u16, 0));
                i += 1;
            }
        }
        let last = i >= data.len();
        let mut lf = [0u32; 286];
        let mut df = [0u32; 30];
        for &(a, d) in &toks {
            if d == 0 {
                lf[a as usize] += 1;
            } else {
                lf[257 + lsym(a as usize)] += 1;
                df[dsym(d as usize)] += 1;
            }
        }
        lf[256] += 1;
        let ll = lengths(&lf, 15);
        let dl = lengths(&df, 15);
        let (lc, dc) = (codes(&ll), codes(&dl));
        // code lengths written one by one (symbols 0..15 only; no run-length codes)
        let mut cf = [0u32; 19];
        for &l in ll.iter().chain(dl.iter()) {
            cf[l as usize] += 1;
        }
        let cl = lengths(&cf, 7);
        let cc = codes(&cl);
        w.put(last as u32, 1);
        w.put(2, 2);
        w.put(286 - 257, 5);
        w.put(30 - 1, 5);
        w.put(19 - 4, 4);
        for &o in &ORDER {
            w.put(cl[o] as u32, 3);
        }
        for &l in ll.iter().chain(dl.iter()) {
            w.put(cc[l as usize], cl[l as usize] as u32);
        }
        for &(a, d) in &toks {
            if d == 0 {
                w.put(lc[a as usize], ll[a as usize] as u32);
            } else {
                let s = lsym(a as usize);
                w.put(lc[257 + s], ll[257 + s] as u32);
                w.put((a - LBASE[s]) as u32, LEXT[s] as u32);
                let t = dsym(d as usize);
                w.put(dc[t], dl[t] as u32);
                w.put((d - DBASE[t]) as u32, DEXT[t] as u32);
            }
        }
        w.put(lc[256], ll[256] as u32);
        if last {
            break;
        }
    }
    w.finish()
}

struct In<'a> {
    d: &'a [u8],
    pos: usize,
    acc: u32,
    n: u32,
}
impl In<'_> {
    fn bits(&mut self, n: u32) -> Option<u32> {
        while self.n < n {
            self.acc |= (*self.d.get(self.pos)? as u32) << self.n;
            self.pos += 1;
            self.n += 8;
        }
        let v = self.acc & ((1u32 << n) - 1);
        self.acc >>= n;
        self.n -= n;
        Some(v)
    }
    fn sym(&mut self, t: &(Vec<u16>, Vec<u16>)) -> Option<usize> {
        let (mut code, mut first, mut index) = (0i32, 0i32, 0i32);
        for len in 1..16 {
            code |= self.bits(1)? as i32;
            let count = t.0[len] as i32;
            if code - first < count {
                return t.1.get((index + code - first) as usize).map(|&v| v as usize);
            }
            index += count;
            first = (first + count) << 1;
            code <<= 1;
        }
        None
    }
}
fn table(len: &[u8]) -> (Vec<u16>, Vec<u16>) {
    let mut count = vec![0u16; 16];
    for &l in len {
        count[l as usize] += 1;
    }
    count[0] = 0;
    let mut syms = Vec::new();
    for l in 1..16 {
        for (s, &x) in len.iter().enumerate() {
            if x == l {
                syms.push(s as u16);
            }
        }
    }
    (count, syms)
}

/// Raw inflate; None on damaged input or more than 400 MB out. A stream cut short keeps what was read.
pub fn inflate(d: &[u8]) -> Option<Vec<u8>> {
    let mut r = In { d, pos: 0, acc: 0, n: 0 };
    let mut out = Vec::new();
    loop {
        let Some(last) = r.bits(1) else { return Some(out) };
        match r.bits(2)? {
            0 => {
                r.acc = 0;
                r.n = 0;
                let n = *d.get(r.pos)? as usize | (*d.get(r.pos + 1)? as usize) << 8;
                r.pos += 4;
                out.extend_from_slice(d.get(r.pos..r.pos + n)?);
                r.pos += n;
            }
            kind @ (1 | 2) => {
                let (lt, dt) = if kind == 1 {
                    let mut l = [8u8; 288];
                    l[144..256].fill(9);
                    l[256..280].fill(7);
                    (table(&l), table(&[5u8; 30]))
                } else {
                    let (nl, nd, nc) = (r.bits(5)? as usize + 257, r.bits(5)? as usize + 1, r.bits(4)? as usize + 4);
                    let mut cl = [0u8; 19];
                    for k in 0..nc {
                        cl[ORDER[k]] = r.bits(3)? as u8;
                    }
                    let ct = table(&cl);
                    let mut l: Vec<u8> = Vec::new();
                    while l.len() < nl + nd {
                        let s = r.sym(&ct)?;
                        let (v, n) = match s {
                            0..=15 => (s as u8, 1),
                            16 => (*l.last()?, 3 + r.bits(2)?),
                            17 => (0, 3 + r.bits(3)?),
                            _ => (0, 11 + r.bits(7)?),
                        };
                        for _ in 0..n {
                            l.push(v);
                        }
                    }
                    (table(&l[..nl]), table(&l[nl..nl + nd]))
                };
                loop {
                    let s = r.sym(&lt)?;
                    if s < 256 {
                        out.push(s as u8);
                    } else if s == 256 {
                        break;
                    } else {
                        let s = s - 257;
                        let len = *LBASE.get(s)? as usize + r.bits(LEXT[s] as u32)? as usize;
                        let t = r.sym(&dt)?;
                        let dist = *DBASE.get(t)? as usize + r.bits(DEXT[t] as u32)? as usize;
                        if dist > out.len() {
                            return None;
                        }
                        for _ in 0..len {
                            out.push(out[out.len() - dist]);
                        }
                    }
                    if out.len() > 400 * 1024 * 1024 {
                        return None;
                    }
                }
            }
            _ => return None,
        }
        if last == 1 {
            return Some(out);
        }
    }
}

fn adler(data: &[u8]) -> u32 {
    let (mut a, mut b) = (1u32, 0u32);
    for c in data.chunks(5000) {
        for &x in c {
            a += x as u32;
            b += a;
        }
        a %= 65521;
        b %= 65521;
    }
    (b << 16) | a
}
pub fn zlib_pack(data: &[u8]) -> Vec<u8> {
    let mut v = vec![0x78, 0xDA];
    v.extend(deflate(data));
    v.extend(adler(data).to_be_bytes());
    v
}
pub fn zlib_unpack(data: &[u8]) -> Option<Vec<u8>> {
    if data.len() < 2 {
        return Some(Vec::new());
    }
    inflate(&data[2..])
}
pub fn crc32(seed: u32, data: &[u8]) -> u32 {
    static T: std::sync::OnceLock<[u32; 256]> = std::sync::OnceLock::new();
    let t = T.get_or_init(|| {
        std::array::from_fn(|i| {
            let mut c = i as u32;
            for _ in 0..8 {
                c = if c & 1 != 0 { 0xEDB88320 ^ (c >> 1) } else { c >> 1 };
            }
            c
        })
    });
    !data.iter().fold(!seed, |c, &b| t[((c ^ b as u32) & 255) as usize] ^ (c >> 8))
}

// ---------- zip (C# ZipItems) ----------

struct Zip {
    f: std::io::BufWriter<std::fs::File>,
    at: u64,
    central: Vec<u8>,
    n: u16,
}
impl Zip {
    fn add(&mut self, name: &str, data: &[u8], dos: u32) -> std::io::Result<()> {
        use std::io::Write;
        let packed = if data.is_empty() { Vec::new() } else { deflate(data) };
        let store = packed.is_empty() || packed.len() >= data.len();
        let body: &[u8] = if store { data } else { &packed };
        if self.at + body.len() as u64 > 0xFFFF_0000 || data.len() as u64 > 0xFFFF_0000 || self.n == u16::MAX - 1 {
            return Err(std::io::Error::other("Too large to zip"));
        }
        let mut common = Vec::new();
        common.extend(20u16.to_le_bytes());
        common.extend(0x0800u16.to_le_bytes()); // UTF-8 names
        common.extend((if store { 0u16 } else { 8 }).to_le_bytes());
        common.extend(dos.to_le_bytes());
        common.extend(crc32(0, data).to_le_bytes());
        common.extend((body.len() as u32).to_le_bytes());
        common.extend((data.len() as u32).to_le_bytes());
        common.extend((name.len() as u16).to_le_bytes());
        common.extend(0u16.to_le_bytes());
        self.f.write_all(&0x04034b50u32.to_le_bytes())?;
        self.f.write_all(&common)?;
        self.f.write_all(name.as_bytes())?;
        self.f.write_all(body)?;
        self.central.extend(0x02014b50u32.to_le_bytes());
        self.central.extend(20u16.to_le_bytes());
        self.central.extend(&common);
        self.central.extend([0u8; 10]);
        self.central.extend((self.at as u32).to_le_bytes());
        self.central.extend(name.as_bytes());
        self.at += 30 + name.len() as u64 + body.len() as u64;
        self.n += 1;
        Ok(())
    }
    fn walk(&mut self, path: &std::path::Path, entry: &str, own: &std::path::Path, dos: u32) -> std::io::Result<()> {
        use std::os::windows::fs::MetadataExt;
        let m = std::fs::symlink_metadata(path)?;
        if m.file_attributes() & 0x400 != 0 && path.is_dir() {
            return Ok(()); // links could loop
        }
        if m.is_dir() {
            let mut any = false;
            for c in std::fs::read_dir(path)? {
                let c = c?;
                any = true;
                self.walk(&c.path(), &format!("{}/{}", entry, c.file_name().to_string_lossy()), own, dos)?;
            }
            if !any {
                self.add(&format!("{}/", entry), &[], dos)?;
            }
        } else if path != own {
            self.add(entry, &std::fs::read(path)?, dos)?;
        }
        Ok(())
    }
}

/// Zips files and folders into a new archive next to the first one; never overwrites. Returns its path.
pub fn zip_create(paths: &[String]) -> std::io::Result<std::path::PathBuf> {
    use std::io::Write;
    use std::path::{Path, PathBuf};
    let err = |m: &str| std::io::Error::other(m.to_string());
    let first = Path::new(paths.first().ok_or_else(|| err("Nothing to zip"))?.trim_end_matches('\\'));
    let dir: PathBuf = first.parent().filter(|d| !d.as_os_str().is_empty()).ok_or_else(|| err("Drives can't be zipped"))?.into();
    let stem = if paths.len() > 1 { None } else if first.is_dir() { first.file_name() } else { first.file_stem() };
    let stem = stem.map(|s| s.to_string_lossy().into_owned()).filter(|s| !s.is_empty()).unwrap_or_else(|| "Archive".into());
    let t = unsafe { windows::Win32::System::SystemInformation::GetLocalTime() };
    let dos = ((((t.wYear.max(1980) - 1980) as u32) << 25) | ((t.wMonth as u32) << 21) | ((t.wDay as u32) << 16)) | ((t.wHour as u32) << 11) | ((t.wMinute as u32) << 5) | (t.wSecond as u32 / 2);
    let part = dir.join(format!("{}.{:08x}.zip.part", stem, unsafe { windows::Win32::System::SystemInformation::GetTickCount() }));
    let made = (|| {
        let f = std::fs::OpenOptions::new().write(true).create_new(true).open(&part)?;
        let mut z = Zip { f: std::io::BufWriter::new(f), at: 0, central: Vec::new(), n: 0 };
        let mut used = std::collections::HashSet::new();
        for p in paths {
            let full = Path::new(p.trim_end_matches('\\'));
            let name = full.file_name().map(|s| s.to_string_lossy().into_owned()).ok_or_else(|| err("Drives can't be zipped"))?;
            let mut unique = name.clone();
            let mut i = 2;
            while !used.insert(unique.to_lowercase()) {
                let n = Path::new(&name);
                let ext = n.extension().map(|e| format!(".{}", e.to_string_lossy())).unwrap_or_default();
                unique = format!("{} {}{}", n.file_stem().unwrap_or_default().to_string_lossy(), i, ext);
                i += 1;
            }
            z.walk(full, &unique, &part, dos)?;
        }
        let (at, size) = (z.at as u32, z.central.len() as u32);
        z.f.write_all(&z.central)?;
        z.f.write_all(&0x06054b50u32.to_le_bytes())?;
        z.f.write_all(&[0; 4])?;
        z.f.write_all(&z.n.to_le_bytes())?;
        z.f.write_all(&z.n.to_le_bytes())?;
        z.f.write_all(&size.to_le_bytes())?;
        z.f.write_all(&at.to_le_bytes())?;
        z.f.write_all(&[0; 2])?;
        z.f.flush()?;
        drop(z);
        let mut target = dir.join(format!("{}.zip", stem));
        let mut i = 2;
        while target.exists() {
            target = dir.join(format!("{} {}.zip", stem, i));
            i += 1;
        }
        std::fs::rename(&part, &target)?;
        Ok(target)
    })();
    if made.is_err() {
        let _ = std::fs::remove_file(&part); // only our own half-written archive
    }
    made
}
