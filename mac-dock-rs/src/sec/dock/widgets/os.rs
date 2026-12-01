//! Small Windows helpers for the widgets: dates and locale text, data files, options, clipboard, dialogs, sounds.
use crate::util::{from_wide, pw, wide};
use std::path::PathBuf;
use std::time::{SystemTime, UNIX_EPOCH};
use windows::core::{PCWSTR, PWSTR};
use windows::Win32::Foundation::*;
use windows::Win32::System::SystemInformation::{GetLocalTime, GetSystemTime};

// ---------- dates ----------
#[derive(Clone, Copy, PartialEq, Debug)]
pub struct Dt {
    pub y: i32,
    pub mo: u32,
    pub d: u32,
    pub h: u32,
    pub mi: u32,
    pub s: u32,
    pub ms: u32,
}

/// Days since 1970-01-01 of a civil date.
pub fn days(y: i32, m: u32, d: u32) -> i64 {
    let y = if m <= 2 { y - 1 } else { y } as i64;
    let era = y.div_euclid(400);
    let yoe = y - era * 400;
    let mp = ((m + 9) % 12) as i64;
    let doy = (153 * mp + 2) / 5 + d as i64 - 1;
    let doe = yoe * 365 + yoe / 4 - yoe / 100 + doy;
    era * 146097 + doe - 719468
}
pub fn civil(z: i64) -> (i32, u32, u32) {
    let z = z + 719468;
    let era = z.div_euclid(146097);
    let doe = z - era * 146097;
    let yoe = (doe - doe / 1460 + doe / 36524 - doe / 146096) / 365;
    let doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    let mp = (5 * doy + 2) / 153;
    let d = (doy - (153 * mp + 2) / 5 + 1) as u32;
    let m = if mp < 10 { mp + 3 } else { mp - 9 } as u32;
    ((yoe + era * 400 + i64::from(m <= 2)) as i32, m, d)
}
/// 0 = Sunday.
pub fn weekday(day: i64) -> u32 {
    (day + 4).rem_euclid(7) as u32
}
pub fn days_in_month(y: i32, m: u32) -> u32 {
    let (ny, nm) = if m == 12 { (y + 1, 1) } else { (y, m + 1) };
    (days(ny, nm, 1) - days(y, m, 1)) as u32
}

impl Dt {
    pub fn from_st(t: SYSTEMTIME) -> Dt {
        Dt { y: t.wYear as i32, mo: t.wMonth as u32, d: t.wDay as u32, h: t.wHour as u32, mi: t.wMinute as u32, s: t.wSecond as u32, ms: t.wMilliseconds as u32 }
    }
    pub fn st(&self) -> SYSTEMTIME {
        SYSTEMTIME { wYear: self.y as u16, wMonth: self.mo as u16, wDayOfWeek: weekday(self.day()) as u16, wDay: self.d as u16, wHour: self.h as u16, wMinute: self.mi as u16, wSecond: self.s as u16, wMilliseconds: self.ms as u16 }
    }
    pub fn day(&self) -> i64 {
        days(self.y, self.mo, self.d)
    }
    /// Seconds since 1970 in the same (naive) time zone.
    pub fn secs(&self) -> i64 {
        self.day() * 86400 + (self.h * 3600 + self.mi * 60 + self.s) as i64
    }
    pub fn from_secs(t: i64) -> Dt {
        let (y, mo, d) = civil(t.div_euclid(86400));
        let r = t.rem_euclid(86400) as u32;
        Dt { y, mo, d, h: r / 3600, mi: r / 60 % 60, s: r % 60, ms: 0 }
    }
    pub fn year_day(&self) -> u32 {
        (self.day() - days(self.y, 1, 1)) as u32 + 1
    }
}

pub fn now() -> Dt {
    Dt::from_st(unsafe { GetLocalTime() })
}
pub fn utc_now() -> Dt {
    Dt::from_st(unsafe { GetSystemTime() })
}
/// Wall-clock seconds since 1970 (UTC), as C# DateTime.UtcNow.
pub fn unix() -> f64 {
    SystemTime::now().duration_since(UNIX_EPOCH).map(|d| d.as_secs_f64()).unwrap_or(0.0)
}
/// .NET DateTime ticks (UTC), the format of `@island-dnd-until`.
pub fn ticks() -> i64 {
    (unix() * 1e7) as i64 + 621_355_968_000_000_000
}
pub fn tick_ms() -> u64 {
    unsafe { windows::Win32::System::SystemInformation::GetTickCount64() }
}

#[link(name = "kernel32")]
extern "system" {
    fn GetTimeFormatEx(locale: PCWSTR, flags: u32, time: *const SYSTEMTIME, format: PCWSTR, out: PWSTR, n: i32) -> i32;
    fn GetDateFormatEx(locale: PCWSTR, flags: u32, date: *const SYSTEMTIME, format: PCWSTR, out: PWSTR, n: i32, calendar: PCWSTR) -> i32;
    fn GetLocaleInfoEx(locale: PCWSTR, kind: u32, out: PWSTR, n: i32) -> i32;
    fn SystemTimeToTzSpecificLocalTimeEx(zone: *const Zone, utc: *const SYSTEMTIME, local: *mut SYSTEMTIME) -> i32;
    fn TzSpecificLocalTimeToSystemTimeEx(zone: *const Zone, local: *const SYSTEMTIME, utc: *mut SYSTEMTIME) -> i32;
}
#[link(name = "advapi32")]
extern "system" {
    fn EnumDynamicTimeZoneInformation(index: u32, zone: *mut Zone) -> u32;
}

fn time_text(t: &Dt, flags: u32) -> String {
    let mut b = [0u16; 80];
    let n = unsafe { GetTimeFormatEx(PCWSTR::null(), flags, &t.st(), PCWSTR::null(), PWSTR(b.as_mut_ptr()), 80) };
    if n > 0 {
        from_wide(&b)
    } else {
        format!("{:02}:{:02}", t.h, t.mi)
    }
}
/// .NET "t".
pub fn short_time(t: &Dt) -> String {
    time_text(t, 2)
}
/// .NET "T".
pub fn long_time(t: &Dt) -> String {
    time_text(t, 0)
}
/// A Windows date picture such as "dddd, d MMMM" in the user's language.
pub fn date_text(t: &Dt, picture: &str) -> String {
    let f = wide(picture);
    let mut b = [0u16; 128];
    let n = unsafe { GetDateFormatEx(PCWSTR::null(), 0, &t.st(), pw(&f), PWSTR(b.as_mut_ptr()), 128, PCWSTR::null()) };
    if n > 0 {
        from_wide(&b)
    } else {
        format!("{:04}-{:02}-{:02}", t.y, t.mo, t.d)
    }
}
fn locale(kind: u32) -> String {
    let mut b = [0u16; 80];
    unsafe { GetLocaleInfoEx(PCWSTR::null(), kind, PWSTR(b.as_mut_ptr()), 80) };
    from_wide(&b)
}
/// 0 = Sunday.
pub fn first_weekday() -> u32 {
    (locale(0x100C).parse::<u32>().unwrap_or(0) + 1) % 7
}
/// Two-letter day name, `d` 0 = Sunday.
pub fn shortest_day(d: u32) -> String {
    locale(0x60 + (d + 6) % 7) // LOCALE_SSHORTESTDAYNAME1 is Monday
}

// ---------- time zones (C# TimeZoneInfo by Windows id) ----------
#[repr(C)]
#[derive(Clone, Copy)]
pub struct Zone {
    bias: i32,
    standard_name: [u16; 32],
    standard_date: SYSTEMTIME,
    standard_bias: i32,
    daylight_name: [u16; 32],
    daylight_date: SYSTEMTIME,
    daylight_bias: i32,
    key: [u16; 128],
    dynamic_off: u8,
}
pub fn zone(id: &str) -> Option<Zone> {
    for i in 0..600 {
        let mut z: Zone = unsafe { std::mem::zeroed() };
        if unsafe { EnumDynamicTimeZoneInformation(i, &mut z) } != 0 {
            break;
        }
        if from_wide(&z.key).eq_ignore_ascii_case(id) {
            return Some(z);
        }
    }
    None
}
/// UTC to a zone's local time (None = this PC's zone).
pub fn to_zone(z: Option<&Zone>, utc: &Dt) -> Dt {
    let mut out = SYSTEMTIME::default();
    let p = z.map(|z| z as *const Zone).unwrap_or(std::ptr::null());
    if unsafe { SystemTimeToTzSpecificLocalTimeEx(p, &utc.st(), &mut out) } != 0 {
        Dt::from_st(out)
    } else {
        *utc
    }
}
/// This PC's local time to UTC; None for a time skipped by daylight saving.
pub fn local_to_utc(local: &Dt) -> Option<Dt> {
    let mut out = SYSTEMTIME::default();
    (unsafe { TzSpecificLocalTimeToSystemTimeEx(std::ptr::null(), &local.st(), &mut out) } != 0).then(|| Dt::from_st(out))
}

// ---------- text ----------
/// User text: keep to the ranges the UI font draws (C# MoreWidget.Clean).
pub fn clean(s: &str) -> String {
    s.chars()
        .map(|c| {
            let u = c as u32;
            if c.is_whitespace() {
                ' '
            } else if (u > 0x20 && u < 0x250) || (0x370..0x530).contains(&u) || (0x2013..=0x2026).contains(&u) || u == 0x20AC {
                c
            } else {
                '?'
            }
        })
        .collect()
}
pub fn cut(s: &str, n: usize) -> String {
    if s.chars().count() > n {
        format!("{}...", s.chars().take(n.saturating_sub(3)).collect::<String>())
    } else {
        s.to_string()
    }
}
pub fn wrap(text: &str, width: usize) -> Vec<String> {
    let mut lines = vec![];
    let mut cur = String::new();
    for word in text.split(' ').filter(|w| !w.is_empty()) {
        if !cur.is_empty() && cur.chars().count() + 1 + word.chars().count() > width {
            lines.push(std::mem::take(&mut cur));
        }
        if !cur.is_empty() {
            cur.push(' ');
        }
        cur.push_str(word);
    }
    if !cur.is_empty() {
        lines.push(cur);
    }
    lines
}

// ---------- data files and options ----------
fn data_file(name: &str) -> PathBuf {
    crate::util::data_dir().join(name)
}
/// Lines of a data file; None when it exists but cannot be read (so it is never overwritten with nothing).
pub fn read_data(name: &str) -> Option<Vec<String>> {
    match std::fs::read_to_string(data_file(name)) {
        Ok(t) => Some(t.trim_start_matches('\u{feff}').lines().map(String::from).collect()),
        Err(e) if e.kind() == std::io::ErrorKind::NotFound => Some(vec![]),
        Err(e) => {
            crate::util::log(&format!("widget read {name}: {e}"));
            None
        }
    }
}
/// Same format as .NET File.WriteAllLines with UTF-8: BOM and CRLF.
pub fn write_data(name: &str, lines: &[String]) {
    let mut s = String::from("\u{feff}");
    for l in lines {
        s.push_str(l);
        s.push_str("\r\n");
    }
    if let Err(e) = std::fs::write(data_file(name), s) {
        crate::util::log(&format!("widget save {name}: {e}"));
    }
}
pub fn opt(key: &str) -> String {
    crate::app().cfg.get_opt(key).unwrap_or_default()
}
pub fn opt_bool(key: &str, def: bool) -> bool {
    crate::app().cfg.ob(key, def)
}
/// Write an `@key value` option ("" restores the default).
pub fn set_opt(key: &str, val: &str) {
    let a = crate::app();
    a.cfg.set_option(key, val);
    a.cfg.reload();
}

// ---------- shell folders ----------
pub fn known_folder(id: &windows::core::GUID) -> String {
    use windows::Win32::UI::Shell::{SHGetKnownFolderPath, KNOWN_FOLDER_FLAG};
    unsafe {
        match SHGetKnownFolderPath(id, KNOWN_FOLDER_FLAG(0), None) {
            Ok(p) => {
                let s = p.to_string().unwrap_or_default();
                windows::Win32::System::Com::CoTaskMemFree(Some(p.0 as *const _));
                s
            }
            Err(_) => String::new(),
        }
    }
}
pub fn pictures() -> String {
    known_folder(&windows::Win32::UI::Shell::FOLDERID_Pictures)
}
pub fn file_name(p: &str) -> String {
    p.trim_end_matches('\\').rsplit('\\').next().unwrap_or("").to_string()
}

/// Shell thumbnail (or icon) of a file or folder. Call on an STA worker.
pub fn thumbnail(path: &str, size: i32) -> Option<crate::gfx::Pixels> {
    use windows::Win32::UI::Shell::*;
    unsafe {
        let w = wide(path);
        let f: IShellItemImageFactory = SHCreateItemFromParsingName(pw(&w), None).ok()?;
        let hbm = f.GetImage(SIZE { cx: size, cy: size }, SIIGBF_BIGGERSIZEOK).ok()?;
        let p = crate::gfx::Pixels::from_hbitmap(hbm);
        let _ = windows::Win32::Graphics::Gdi::DeleteObject(hbm.into());
        p.map(|p| p.fit(size))
    }
}
/// Run on an STA worker thread.
pub fn spawn_sta(f: impl FnOnce() + Send + 'static) {
    std::thread::spawn(move || unsafe {
        use windows::Win32::System::Com::*;
        let _ = CoInitializeEx(None, COINIT_APARTMENTTHREADED);
        f();
        CoUninitialize();
    });
}
/// Run on an MTA worker thread (radios, audio).
pub fn spawn_mta(f: impl FnOnce() + Send + 'static) {
    std::thread::spawn(move || unsafe {
        use windows::Win32::System::Com::*;
        let _ = CoInitializeEx(None, COINIT_MULTITHREADED);
        f();
        CoUninitialize();
    });
}

// ---------- clipboard ----------
pub fn copy(text: &str) {
    if !text.is_empty() {
        crate::island::set_clipboard_text(text);
    }
}
pub fn clipboard_text() -> Option<String> {
    use windows::Win32::System::DataExchange::*;
    use windows::Win32::System::Memory::*;
    unsafe {
        OpenClipboard(None).ok()?;
        let r = GetClipboardData(13).ok().and_then(|h| {
            let g = HGLOBAL(h.0);
            let p = GlobalLock(g) as *const u16;
            if p.is_null() {
                return None;
            }
            let max = GlobalSize(g) / 2;
            let mut n = 0;
            while n < max && *p.add(n) != 0 {
                n += 1;
            }
            let s = String::from_utf16_lossy(std::slice::from_raw_parts(p, n));
            let _ = GlobalUnlock(g);
            Some(s)
        });
        let _ = CloseClipboard();
        r
    }
}
/// Put an opaque top-down BGRA picture on the clipboard (CF_DIB).
pub fn copy_image(w: i32, h: i32, bgra: &[u8]) {
    use windows::Win32::Graphics::Gdi::BITMAPINFOHEADER;
    use windows::Win32::System::DataExchange::*;
    use windows::Win32::System::Memory::*;
    unsafe {
        let head = std::mem::size_of::<BITMAPINFOHEADER>();
        let Ok(m) = GlobalAlloc(GMEM_MOVEABLE, head + bgra.len()) else { return };
        let p = GlobalLock(m) as *mut u8;
        if p.is_null() {
            let _ = GlobalFree(Some(m));
            return;
        }
        let bi = BITMAPINFOHEADER { biSize: head as u32, biWidth: w, biHeight: h, biPlanes: 1, biBitCount: 32, ..Default::default() };
        std::ptr::copy_nonoverlapping(&bi as *const _ as *const u8, p, head);
        let row = (w * 4) as usize;
        for y in 0..h as usize {
            std::ptr::copy_nonoverlapping(bgra.as_ptr().add((h as usize - 1 - y) * row), p.add(head + y * row), row);
        }
        let _ = GlobalUnlock(m);
        if OpenClipboard(None).is_err() {
            let _ = GlobalFree(Some(m));
            return;
        }
        let _ = EmptyClipboard();
        if SetClipboardData(8, Some(HANDLE(m.0))).is_err() {
            let _ = GlobalFree(Some(m));
        }
        let _ = CloseClipboard();
    }
}
/// Save an opaque top-down BGRA picture as PNG (GDI+).
pub fn save_png(path: &str, w: i32, h: i32, bgra: &[u8]) {
    use windows::Win32::Graphics::GdiPlus::*;
    crate::gfx::init();
    unsafe {
        let mut bmp: *mut GpBitmap = std::ptr::null_mut();
        GdipCreateBitmapFromScan0(w, h, w * 4, 0x000E200B, Some(bgra.as_ptr()), &mut bmp);
        if bmp.is_null() {
            return;
        }
        let png = windows::core::GUID::from_u128(0x557cf406_1a04_11d3_9a73_0000f81ef32e);
        let p = wide(path);
        let r = GdipSaveImageToFile(bmp as *mut GpImage, pw(&p), &png, std::ptr::null());
        if r != Status(0) {
            crate::util::log(&format!("widget save png {path}: {r:?}"));
        }
        GdipDisposeImage(bmp as *mut GpImage);
    }
}

// ---------- dialogs ----------
pub fn pick_folder(owner_title: &str, initial: &str) -> Option<String> {
    use windows::Win32::System::Com::*;
    use windows::Win32::UI::Shell::*;
    unsafe {
        let d: IFileOpenDialog = CoCreateInstance(&FileOpenDialog, None, CLSCTX_INPROC_SERVER).ok()?;
        let o = d.GetOptions().ok()?;
        d.SetOptions(o | FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM).ok()?;
        let t = wide(owner_title);
        let _ = d.SetTitle(pw(&t));
        let i = wide(initial);
        if let Ok(item) = SHCreateItemFromParsingName::<_, _, IShellItem>(pw(&i), None) {
            let _ = d.SetFolder(&item);
        }
        d.Show(None).ok()?;
        let item = d.GetResult().ok()?;
        let p = item.GetDisplayName(SIGDN_FILESYSPATH).ok()?;
        let s = p.to_string().ok();
        CoTaskMemFree(Some(p.0 as *const _));
        s
    }
}
pub fn save_dialog(file: &str, initial_dir: &str) -> Option<String> {
    use windows::Win32::UI::Controls::Dialogs::*;
    let mut buf = [0u16; 1024];
    for (i, c) in file.encode_utf16().enumerate() {
        buf[i] = c;
    }
    let filter: Vec<u16> = "PNG image\0*.png\0\0".encode_utf16().collect();
    let dir = wide(initial_dir);
    let ext = wide("png");
    let mut o = OPENFILENAMEW { lStructSize: std::mem::size_of::<OPENFILENAMEW>() as u32, lpstrFilter: pw(&filter), lpstrFile: PWSTR(buf.as_mut_ptr()), nMaxFile: buf.len() as u32, lpstrInitialDir: pw(&dir), lpstrDefExt: pw(&ext), Flags: OFN_OVERWRITEPROMPT | OFN_NOCHANGEDIR, ..Default::default() };
    unsafe { GetSaveFileNameW(&mut o).as_bool().then(|| from_wide(&buf)) }
}
pub fn message(text: &str) {
    use windows::Win32::UI::WindowsAndMessaging::*;
    let t = wide(text);
    let c = wide("MacDock");
    unsafe {
        MessageBoxW(None, pw(&t), pw(&c), MB_OK | MB_TOPMOST);
    }
}

// ---------- sounds ----------
/// C# SystemSounds.Asterisk.
pub fn asterisk() {
    use windows::Win32::UI::WindowsAndMessaging::MB_ICONASTERISK;
    unsafe {
        let _ = windows::Win32::System::Diagnostics::Debug::MessageBeep(MB_ICONASTERISK);
    }
}
/// A soft two-note chime, built in memory (C# Chime).
pub fn chime() {
    use windows::Win32::Media::Audio::*;
    static WAVE: std::sync::OnceLock<Vec<u8>> = std::sync::OnceLock::new();
    let w = WAVE.get_or_init(|| {
        const RATE: u32 = 22050;
        let n = RATE * 9 / 10;
        let mut m = Vec::with_capacity(44 + n as usize * 2);
        m.extend_from_slice(b"RIFF");
        m.extend_from_slice(&(36 + n * 2).to_le_bytes());
        m.extend_from_slice(b"WAVEfmt ");
        m.extend_from_slice(&16u32.to_le_bytes());
        m.extend_from_slice(&1u16.to_le_bytes());
        m.extend_from_slice(&1u16.to_le_bytes());
        m.extend_from_slice(&RATE.to_le_bytes());
        m.extend_from_slice(&(RATE * 2).to_le_bytes());
        m.extend_from_slice(&2u16.to_le_bytes());
        m.extend_from_slice(&16u16.to_le_bytes());
        m.extend_from_slice(b"data");
        m.extend_from_slice(&(n * 2).to_le_bytes());
        let note = |t: f64, from: f64, hz: f64| {
            let x = t - from;
            if x < 0.0 {
                0.0
            } else {
                (2.0 * std::f64::consts::PI * hz * x).sin() * (-5.0 * x).exp() * (x * 120.0).min(1.0)
            }
        };
        for i in 0..n {
            let t = i as f64 / RATE as f64;
            let v = note(t, 0.0, 880.0) + note(t, 0.22, 1175.0);
            m.extend_from_slice(&((v * 6000.0) as i16).to_le_bytes());
        }
        m
    });
    unsafe {
        let _ = PlaySoundW(PCWSTR(w.as_ptr() as *const u16), None, SND_MEMORY | SND_ASYNC | SND_NODEFAULT);
    }
}
