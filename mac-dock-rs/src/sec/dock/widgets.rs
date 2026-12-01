//! Section "dock" submodule. Hooks are called from src/sec/dock.rs; keep their signatures.
#![allow(dead_code, unused_variables)]
use crate::ext::*;
use windows::Win32::Foundation::*;

pub fn start() {}
pub fn settings_rows(page: u32) -> Vec<Row> { vec![] }
pub fn pick_opts(key: &str) -> &'static [(&'static str, &'static str)] { &[] }
pub fn pick_default(key: &str) -> &'static str { "" }
pub fn option_changed(key: &str) {}
pub fn button(id: &str) {}
pub unsafe fn proc(h: HWND, m: u32, wp: WPARAM, lp: LPARAM, id: isize) -> Option<LRESULT> { None }
