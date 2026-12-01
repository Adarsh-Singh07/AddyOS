//! Settings access, folders (C# ShotFolder / RecordFolder), clipboard, shell actions, dialogs and the UI event queue.
use crate::util::{from_wide, log, wide};
use std::path::PathBuf;
use std::sync::atomic::{AtomicIsize, Ordering};
use std::sync::Mutex;
use windows::core::{GUID, PCWSTR};
use windows::Win32::Foundation::*;
use windows::Win32::System::Com::*;
use windows::Win32::System::DataExchange::*;
use windows::Win32::System::Memory::*;
use windows::Win32::UI::Shell::Common::ITEMIDLIST;
use windows::Win32::UI::Shell::*;
use windows::Win32::UI::WindowsAndMessaging::*;

// ---------- settings (dock.txt). UI thread only. ----------

pub fn on(key: &str, def: bool) -> bool {
    crate::app().cfg.ob(key, def)
}
pub fn opt(key: &str) -> Option<String> {
    crate::app().cfg.get_opt(key).filter(|v| !v.is_empty())
}
pub fn os(key: &str, def: &str) -> String {
    crate::app().cfg.os(key, def)
}
pub fn set(key: &str, v: &str) {
    let a = crate::app();
    a.cfg.set_option(key, v);
    a.cfg.reload();
}
pub fn set_on(key: &str, v: bool) {
    set(key, if v { "on" } else { "off" });
}

// ---------- events from worker threads ----------

pub enum Ev {
    Toast(String),
    /// Island pop-up (text, sub, 0 good / 1 warn / 2 bad).
    Pop(String, String, u8),
    /// A recording is on disk.
    Recorded(PathBuf),
    Thumb(String, Option<crate::gfx::Pixels>),
    Downloaded(String),
    FolderPicked(&'static str, PathBuf),
    Zipped(Result<PathBuf, String>),
    Redraw,
}

static QUEUE: Mutex<Vec<Ev>> = Mutex::new(Vec::new());
pub static MSG: AtomicIsize = AtomicIsize::new(0);
pub const WM_EV: u32 = WM_APP + 61;

pub fn post(e: Ev) {
    QUEUE.lock().unwrap().push(e);
    let h = MSG.load(Ordering::Relaxed);
    if h != 0 {
        unsafe {
            let _ = PostMessageW(Some(HWND(h as *mut _)), WM_EV, WPARAM(0), LPARAM(0));
        }
    }
}
pub fn take() -> Vec<Ev> {
    std::mem::take(&mut *QUEUE.lock().unwrap())
}

// ---------- folders ----------

pub fn known(id: &GUID, fallback: &str) -> PathBuf {
    unsafe {
        if let Ok(p) = SHGetKnownFolderPath(id, KNOWN_FOLDER_FLAG(0), None) {
            let s = p.to_string().unwrap_or_default();
            CoTaskMemFree(Some(p.0 as *const _));
            if !s.is_empty() {
                return s.into();
            }
        }
    }
    PathBuf::from(std::env::var("USERPROFILE").unwrap_or_default()).join(fallback)
}
pub fn pictures() -> PathBuf {
    known(&FOLDERID_Pictures, "Pictures")
}
pub fn videos() -> PathBuf {
    known(&FOLDERID_Videos, "Videos")
}
pub fn downloads() -> PathBuf {
    known(&FOLDERID_Downloads, "Downloads")
}

/// The two folder settings: screenshots (capture-folder) and recordings (record-folder).
#[derive(Clone, Copy, PartialEq)]
pub enum Kind {
    Shots,
    Records,
}
impl Kind {
    pub fn key(self) -> &'static str {
        if self == Kind::Shots { "capture-folder" } else { "record-folder" }
    }
    pub fn word(self) -> &'static str {
        if self == Kind::Shots { "screenshots" } else { "recordings" }
    }
    pub fn default(self) -> PathBuf {
        if self == Kind::Shots { pictures().join("Screenshots") } else { videos().join("Screen Recordings") }
    }
    pub fn fallback(self) -> PathBuf {
        crate::util::data_dir().join(if self == Kind::Shots { "Screenshots" } else { "Recordings" })
    }
    pub fn current(self) -> PathBuf {
        opt(self.key()).map(PathBuf::from).unwrap_or_else(|| self.default())
    }
    /// The folder to save into right now.
    pub fn resolve(self) -> PathBuf {
        let want = self.current();
        let Some(why) = problem(&want) else { return want };
        log(&format!("{} folder {}: {}", self.word(), want.display(), why));
        super::toast(&format!("Can't save to {}: using MacDock's folder", short(&want.to_string_lossy())));
        let f = self.fallback();
        let _ = std::fs::create_dir_all(&f);
        f
    }
    pub fn open(self) {
        crate::sys::shell_open(&self.resolve().to_string_lossy());
    }
    pub fn reset(self) {
        set(self.key(), "");
    }
}

/// None when the folder exists (or could be made) and a file can be written in it; otherwise why not.
pub fn problem(folder: &std::path::Path) -> Option<String> {
    if folder.as_os_str().is_empty() || !folder.is_absolute() {
        return Some("Choose a full folder path.".into());
    }
    if let Err(e) = std::fs::create_dir_all(folder) {
        return Some(e.to_string());
    }
    let probe = folder.join(format!("macdock-write-test-{}.tmp", unsafe { windows::Win32::System::SystemInformation::GetTickCount64() }));
    match std::fs::OpenOptions::new().write(true).create_new(true).open(&probe) {
        Ok(f) => {
            drop(f);
            let _ = std::fs::remove_file(&probe);
            None
        }
        Err(e) => Some(e.to_string()),
    }
}

pub fn short(p: &str) -> String {
    let c: Vec<char> = p.chars().collect();
    if c.len() <= 38 {
        return p.into();
    }
    format!("{}…{}", c[..3].iter().collect::<String>(), c[c.len() - 32..].iter().collect::<String>())
}

// ---------- shell dialogs (each on its own STA thread, so animations keep running) ----------

unsafe fn item_path(i: &IShellItem) -> Option<PathBuf> {
    let p = i.GetDisplayName(SIGDN_FILESYSPATH).ok()?;
    let s = p.to_string().ok();
    CoTaskMemFree(Some(p.0 as *const _));
    s.map(PathBuf::from)
}

/// Folder picker; the choice arrives as Ev::FolderPicked(what, path).
pub fn pick_folder(what: &'static str, title: &str, start: Option<PathBuf>) {
    static BUSY: AtomicIsize = AtomicIsize::new(0);
    if BUSY.swap(1, Ordering::SeqCst) != 0 {
        return;
    }
    let title = title.to_string();
    std::thread::spawn(move || unsafe {
        let _ = CoInitializeEx(None, COINIT_APARTMENTTHREADED);
        let r: windows::core::Result<()> = (|| {
            let d: IFileOpenDialog = CoCreateInstance(&FileOpenDialog, None, CLSCTX_ALL)?;
            d.SetOptions(d.GetOptions()? | FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM)?;
            let t = wide(&title);
            d.SetTitle(PCWSTR(t.as_ptr()))?;
            if let Some(s) = start {
                let w = wide(&s.to_string_lossy());
                if let Ok(it) = SHCreateItemFromParsingName::<_, _, IShellItem>(PCWSTR(w.as_ptr()), None) {
                    let _ = d.SetFolder(&it);
                }
            }
            d.Show(None)?;
            if let Some(p) = item_path(&d.GetResult()?) {
                post(Ev::FolderPicked(what, p));
            }
            Ok(())
        })();
        let _ = r;
        CoUninitialize();
        BUSY.store(0, Ordering::SeqCst);
    });
}

/// Multi-file picker for the image tools; runs `done` on the dialog thread.
pub fn pick_files(title: &str, done: impl FnOnce(Vec<String>) + Send + 'static) {
    let title = title.to_string();
    std::thread::spawn(move || unsafe {
        let _ = CoInitializeEx(None, COINIT_APARTMENTTHREADED);
        let r: windows::core::Result<Vec<String>> = (|| {
            let d: IFileOpenDialog = CoCreateInstance(&FileOpenDialog, None, CLSCTX_ALL)?;
            d.SetOptions(d.GetOptions()? | FOS_ALLOWMULTISELECT | FOS_FORCEFILESYSTEM)?;
            let t = wide(&title);
            d.SetTitle(PCWSTR(t.as_ptr()))?;
            let (n, s) = (wide("Images and PDF"), wide("*.jpg;*.jpeg;*.jfif;*.png;*.bmp;*.tif;*.tiff;*.gif;*.pdf"));
            d.SetFileTypes(&[Common::COMDLG_FILTERSPEC { pszName: PCWSTR(n.as_ptr()), pszSpec: PCWSTR(s.as_ptr()) }])?;
            d.Show(None)?;
            let all = d.GetResults()?;
            let mut v = Vec::new();
            for i in 0..all.GetCount()? {
                if let Some(p) = item_path(&all.GetItemAt(i)?) {
                    v.push(p.to_string_lossy().into_owned());
                }
            }
            Ok(v)
        })();
        if let Ok(v) = r {
            done(v);
        }
        CoUninitialize();
    });
}

// ---------- shell actions ----------

unsafe fn pidl(path: &str) -> Option<*mut ITEMIDLIST> {
    let w = wide(path);
    let mut p: *mut ITEMIDLIST = std::ptr::null_mut();
    SHParseDisplayName(PCWSTR(w.as_ptr()), None, &mut p, 0, None).ok()?;
    Some(p)
}

pub fn show_in_folder(path: String) {
    std::thread::spawn(move || unsafe {
        let _ = CoInitializeEx(None, COINIT_APARTMENTTHREADED);
        if let Some(p) = pidl(&path) {
            if SHOpenFolderAndSelectItems(p, None, 0).is_err() {
                super::toast("Couldn't open the folder");
            }
            CoTaskMemFree(Some(p as *const _));
        }
        CoUninitialize();
    });
}

pub fn open_with(path: String) {
    std::thread::spawn(move || unsafe {
        let _ = CoInitializeEx(None, COINIT_APARTMENTTHREADED);
        let w = wide(&path);
        let info = OPENASINFO { pcszFile: PCWSTR(w.as_ptr()), pcszClass: PCWSTR::null(), oaifInFlags: OAIF_EXEC };
        let _ = SHOpenWithDialog(None, &info);
        CoUninitialize();
    });
}

/// Move to the Recycle Bin.
pub fn recycle(path: String) {
    std::thread::spawn(move || unsafe {
        let mut from = wide(&path);
        from.push(0); // double-terminated list
        let mut op = SHFILEOPSTRUCTW { wFunc: FO_DELETE, pFrom: PCWSTR(from.as_ptr()), fFlags: (FOF_ALLOWUNDO.0 | FOF_NOCONFIRMATION.0 | FOF_SILENT.0) as u16, ..Default::default() };
        if SHFileOperationW(&mut op) == 0 {
            super::toast("Moved to the Recycle Bin");
        } else {
            super::toast("Couldn't delete that file");
        }
    });
}

/// Drag files out into any app: Copy / Link only, so originals are never moved. Blocks until dropped.
pub fn drag_out(owner: HWND, paths: &[String]) -> bool {
    use windows::Win32::System::Ole::{DROPEFFECT_COPY, DROPEFFECT_LINK};
    unsafe {
        let _ = windows::Win32::System::Ole::OleInitialize(None);
        let ids: Vec<*mut ITEMIDLIST> = paths.iter().filter_map(|p| pidl(p)).collect();
        if ids.is_empty() {
            return false;
        }
        let list: Vec<*const ITEMIDLIST> = ids.iter().map(|&p| p as *const _).collect();
        let ok = (|| -> windows::core::Result<()> {
            let arr = SHCreateShellItemArrayFromIDLists(&list)?;
            let data: IDataObject = arr.BindToHandler(None, &BHID_DataObject)?;
            SHDoDragDrop(Some(owner), &data, None, DROPEFFECT_COPY | DROPEFFECT_LINK)?;
            Ok(())
        })()
        .is_ok();
        for p in ids {
            CoTaskMemFree(Some(p as *const _));
        }
        ok
    }
}

/// Shell thumbnail (or icon) as premultiplied pixels. Call on a COM-initialised thread.
pub fn shell_thumb(path: &str, size: i32) -> Option<crate::gfx::Pixels> {
    unsafe {
        let w = wide(path);
        let f: IShellItemImageFactory = SHCreateItemFromParsingName(PCWSTR(w.as_ptr()), None).ok()?;
        let bmp = f.GetImage(SIZE { cx: size, cy: size }, SIIGBF_BIGGERSIZEOK).ok()?;
        let p = crate::gfx::Pixels::from_hbitmap(bmp);
        let _ = windows::Win32::Graphics::Gdi::DeleteObject(bmp.into());
        p
    }
}

// ---------- clipboard ----------

unsafe fn global(bytes: &[u8]) -> Option<HANDLE> {
    let h = GlobalAlloc(GMEM_MOVEABLE, bytes.len()).ok()?;
    let p = GlobalLock(h) as *mut u8;
    if p.is_null() {
        return None;
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), p, bytes.len());
    let _ = GlobalUnlock(h);
    Some(HANDLE(h.0))
}

fn put_clipboard(items: Vec<(u32, Vec<u8>)>) -> bool {
    unsafe {
        for _ in 0..5 {
            if OpenClipboard(Some(HWND(MSG.load(Ordering::Relaxed) as *mut _))).is_ok() {
                let _ = EmptyClipboard();
                let mut ok = true;
                for (f, b) in &items {
                    ok &= global(b).map(|h| SetClipboardData(*f, Some(h)).is_ok()).unwrap_or(false);
                }
                let _ = CloseClipboard();
                return ok;
            }
            std::thread::sleep(std::time::Duration::from_millis(80));
        }
        false
    }
}

/// CF_DIB bytes (bottom-up 32-bit) of a top-down BGRA picture.
fn dib(w: i32, h: i32, bgra: &[u8]) -> Vec<u8> {
    let mut v = Vec::with_capacity(40 + bgra.len());
    for x in [40u32, w as u32, h as u32, 1 | (32 << 16), 0, bgra.len() as u32, 0, 0, 0, 0] {
        v.extend(x.to_le_bytes());
    }
    for row in bgra.chunks_exact(w as usize * 4).rev() {
        v.extend_from_slice(row);
    }
    v
}
fn hdrop(paths: &[String]) -> Vec<u8> {
    let mut v = Vec::new();
    for x in [20u32, 0, 0, 0, 1] {
        v.extend(x.to_le_bytes()); // DROPFILES, wide
    }
    for p in paths {
        v.extend(p.encode_utf16().chain([0]).flat_map(u16::to_le_bytes));
    }
    v.extend([0, 0]);
    v
}

/// Copy a picture and / or a file reference.
pub fn copy(image: Option<(i32, i32, &[u8])>, files: &[String]) -> bool {
    let mut items = Vec::new();
    if !files.is_empty() {
        items.push((15, hdrop(files))); // CF_HDROP
    }
    if let Some((w, h, px)) = image {
        items.push((8, dib(w, h, px))); // CF_DIB
    }
    !items.is_empty() && put_clipboard(items)
}
pub fn copy_text(t: &str) -> bool {
    put_clipboard(vec![(13, t.encode_utf16().chain([0]).flat_map(u16::to_le_bytes).collect())])
}
pub fn paste_text() -> Option<String> {
    unsafe {
        OpenClipboard(None).ok()?;
        let r = GetClipboardData(13).ok().and_then(|h| {
            let g = HGLOBAL(h.0);
            let p = GlobalLock(g) as *const u16;
            if p.is_null() {
                return None;
            }
            let v = std::slice::from_raw_parts(p, GlobalSize(g) / 2);
            let s = from_wide(v);
            let _ = GlobalUnlock(g);
            Some(s)
        });
        let _ = CloseClipboard();
        r
    }
}

// ---------- time (.NET ticks, local) ----------

#[derive(Clone, Copy)]
pub struct Date {
    pub y: i64,
    pub m: i64,
    pub d: i64,
}
fn days_from_civil(y: i64, m: i64, d: i64) -> i64 {
    let y = if m <= 2 { y - 1 } else { y };
    let era = y.div_euclid(400);
    let yoe = y - era * 400;
    let doy = (153 * ((m + 9) % 12) + 2) / 5 + d - 1;
    era * 146097 + yoe * 365 + yoe / 4 - yoe / 100 + doy
}
pub fn civil(days_since_0001: i64) -> Date {
    let z = days_since_0001 + days_from_civil(1, 1, 1);
    let era = z.div_euclid(146097);
    let doe = z - era * 146097;
    let yoe = (doe - doe / 1460 + doe / 36524 - doe / 146096) / 365;
    let doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    let mp = (5 * doy + 2) / 153;
    let m = if mp < 10 { mp + 3 } else { mp - 9 };
    Date { y: yoe + era * 400 + (m <= 2) as i64, m, d: doy - (153 * mp + 2) / 5 + 1 }
}
pub const SEC: i64 = 10_000_000;
pub const DAY: i64 = 86_400 * SEC;
pub fn now_ticks() -> i64 {
    let t = unsafe { windows::Win32::System::SystemInformation::GetLocalTime() };
    let days = days_from_civil(t.wYear as i64, t.wMonth as i64, t.wDay as i64) - days_from_civil(1, 1, 1);
    days * DAY + (t.wHour as i64 * 3600 + t.wMinute as i64 * 60 + t.wSecond as i64) * SEC + t.wMilliseconds as i64 * 10_000
}
/// "2026-11-28 13.05.09" (sep "." for screenshots, "" for recordings).
pub fn stamp(sep: &str) -> String {
    let t = unsafe { windows::Win32::System::SystemInformation::GetLocalTime() };
    format!("{:04}-{:02}-{:02} {:02}{sep}{:02}{sep}{:02}", t.wYear, t.wMonth, t.wDay, t.wHour, t.wMinute, t.wSecond)
}
