//! Shell actions of stack items: open off the UI thread, copy text, drag a file out.
use crate::util::{pw, wide};
use windows::Win32::Foundation::*;
use windows::Win32::System::Com::{CoInitializeEx, IDataObject, COINIT_APARTMENTTHREADED};
use windows::Win32::System::DataExchange::*;
use windows::Win32::System::Memory::*;
use windows::Win32::System::Ole::{DROPEFFECT_COPY, DROPEFFECT_LINK, DROPEFFECT_MOVE};
use windows::Win32::UI::Shell::*;

/// ShellExecute can block about a second on the Explorer handshake: never on the UI thread.
pub fn open(path: &str) {
    let p = path.to_string();
    std::thread::spawn(move || unsafe {
        let _ = CoInitializeEx(None, COINIT_APARTMENTTHREADED);
        crate::sys::shell_open(&p);
    });
}

pub fn copy_text(owner: HWND, text: &str) {
    unsafe {
        if OpenClipboard(Some(owner)).is_err() {
            return;
        }
        let _ = EmptyClipboard();
        let w = wide(text);
        if let Ok(mem) = GlobalAlloc(GMEM_MOVEABLE, w.len() * 2) {
            let p = GlobalLock(mem) as *mut u16;
            if !p.is_null() {
                std::ptr::copy_nonoverlapping(w.as_ptr(), p, w.len());
                let _ = GlobalUnlock(mem);
                let _ = SetClipboardData(13 /* CF_UNICODETEXT */, Some(HANDLE(mem.0)));
            }
        }
        let _ = CloseClipboard();
    }
}

/// Modal OLE drag of one file or folder (to the Recycle Bin, Explorer, the desktop...).
pub fn drag_out(owner: HWND, path: &str) {
    unsafe {
        let w = wide(path);
        let Ok(item) = SHCreateItemFromParsingName::<_, _, IShellItem>(pw(&w), None) else { return };
        let Ok(data) = item.BindToHandler::<_, IDataObject>(None, &BHID_DataObject) else { return };
        let _ = SHDoDragDrop(Some(owner), &data, None, DROPEFFECT_MOVE | DROPEFFECT_COPY | DROPEFFECT_LINK);
    }
}
