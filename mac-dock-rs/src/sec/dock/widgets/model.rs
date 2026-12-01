//! The widget trait, popover rows and effects (C# DockWidget, WidgetRow, IWidgetMenu).
use super::paint::Tile;
use crate::gfx::Img;
use std::rc::Rc;

pub const WHITE: u32 = 0xFFFFFFFF;
pub const BLUE: u32 = 0xFF0A84FF;
pub const GREEN: u32 = 0xFF30D158;
pub const RED: u32 = 0xFFFF453A;
pub const ORANGE: u32 = 0xFFFF9F0A;
/// Secondary text on dark tiles (C# MoreWidget.Soft).
pub const SOFT: u32 = 0xBEFFFFFF;

pub fn rgb(v: u32) -> u32 {
    0xFF00_0000 | v
}
/// CPU / disk load colour (C# DockWidget.Ramp).
pub fn ramp(f: f32) -> u32 {
    if f > 0.85 {
        RED
    } else if f > 0.65 {
        ORANGE
    } else {
        GREEN
    }
}

/// Static description. `key` is the dock.txt option (`@widget-<id>`), the same as the C# build.
pub struct Meta {
    pub id: &'static str,
    pub key: &'static str,
    pub name: &'static str,
    pub desc: &'static str,
    pub cat: &'static str,
    pub def: bool,
}

macro_rules! meta {
    ($id:literal, $name:literal, $cat:literal, $def:literal, $desc:literal) => {
        &$crate::sec::dock::widgets::model::Meta { id: $id, key: concat!("widget-", $id), name: $name, desc: $desc, cat: $cat, def: $def }
    };
}
pub(crate) use meta;

#[derive(Clone, Copy, PartialEq)]
pub enum Kind {
    Title,
    Big,
    Text,
    Bar,
    Btns,
    Hist,
    Cal,
    Gap,
    Entry,
    Cells,
    Pic,
}

/// One line of a popover panel. Actions are widget-defined ids (never 0; 0 means "not clickable").
#[derive(Clone)]
pub struct Row {
    pub kind: Kind,
    pub text: String,
    pub sub: String,
    pub frac: f32,
    pub col: u32,
    pub hist: Vec<f32>,
    /// bar: clicking or dragging calls `Widget::frac(on_frac, 0..1)`.
    pub on_frac: u32,
    pub btns: Vec<(String, u32)>,
    pub btn_on: Vec<bool>,
    /// btns: a picture per button instead of its text.
    pub imgs: Vec<Rc<Img>>,
    pub img: Option<Rc<Img>>,
    pub on_click: u32,
    /// entry: only this button is clickable.
    pub side: Option<String>,
    /// cells: a labelled strip of coloured boxes.
    pub cells: Vec<(String, u32)>,
    /// pic: a module grid (QR code), drawn pixel exact.
    pub grid: Option<Rc<super::qr::Grid>>,
}
impl Row {
    fn of(kind: Kind) -> Row {
        Row { kind, text: String::new(), sub: String::new(), frac: 0.0, col: BLUE, hist: vec![], on_frac: 0, btns: vec![], btn_on: vec![], imgs: vec![], img: None, on_click: 0, side: None, cells: vec![], grid: None }
    }
    pub fn title(t: impl Into<String>) -> Row {
        Row { text: t.into(), ..Row::of(Kind::Title) }
    }
    pub fn big(t: impl Into<String>, sub: impl Into<String>) -> Row {
        Row { text: t.into(), sub: sub.into(), ..Row::of(Kind::Big) }
    }
    pub fn line(t: impl Into<String>, sub: impl Into<String>) -> Row {
        Row { text: t.into(), sub: sub.into(), ..Row::of(Kind::Text) }
    }
    pub fn bar(t: impl Into<String>, val: impl Into<String>, frac: f32, col: u32) -> Row {
        Row { text: t.into(), sub: val.into(), frac, col, ..Row::of(Kind::Bar) }
    }
    pub fn graph(h: &[f32], col: u32) -> Row {
        Row { hist: h.to_vec(), col, ..Row::of(Kind::Hist) }
    }
    pub fn gap() -> Row {
        Row::of(Kind::Gap)
    }
    pub fn calendar() -> Row {
        Row::of(Kind::Cal)
    }
    pub fn picture(g: Rc<super::qr::Grid>) -> Row {
        Row { grid: Some(g), ..Row::of(Kind::Pic) }
    }
    pub fn cells(t: impl Into<String>, cells: Vec<(String, u32)>) -> Row {
        Row { text: t.into(), cells, ..Row::of(Kind::Cells) }
    }
    pub fn entry(img: Option<Rc<Img>>, t: impl Into<String>, sub: impl Into<String>, click: u32) -> Row {
        Row { img, text: t.into(), sub: sub.into(), on_click: click, ..Row::of(Kind::Entry) }
    }
    pub fn buttons<S: Into<String>>(b: impl IntoIterator<Item = (S, u32)>) -> Row {
        Row { btns: b.into_iter().map(|(s, a)| (s.into(), a)).collect(), ..Row::of(Kind::Btns) }
    }
    pub fn lit(mut self, on: &[bool]) -> Row {
        self.btn_on = on.to_vec();
        self
    }
    pub fn color(mut self, c: u32) -> Row {
        self.col = c;
        self
    }
    pub fn side(mut self, s: impl Into<String>, click: u32) -> Row {
        self.side = Some(s.into());
        self.on_click = click;
        self
    }
}

/// Things a widget asks the host to do; they run after the widget's borrow is released, so they may pump messages.
pub enum Fx {
    Close,
    /// Close the panel, ask for text, then `Widget::prompted(id, text)`; `reopen` shows the panel again.
    Prompt { title: String, initial: String, id: u32, reopen: bool },
    PickFolder { title: &'static str, initial: String, id: u32 },
    SavePng { file: &'static str, id: u32 },
    /// `Widget::act(id)` after the delay.
    Later(u32, u32),
    Run(Box<dyn FnOnce()>),
    /// Open this widget's panel at the bottom centre of the primary screen (ringing widgets).
    Show,
}

#[derive(Default)]
pub struct Cx(pub Vec<Fx>);
impl Cx {
    pub fn close(&mut self) {
        self.0.push(Fx::Close);
    }
    pub fn prompt(&mut self, id: u32, title: impl Into<String>, initial: impl Into<String>) {
        self.0.push(Fx::Prompt { title: title.into(), initial: initial.into(), id, reopen: false });
    }
    pub fn later(&mut self, ms: u32, id: u32) {
        self.0.push(Fx::Later(ms, id));
    }
    pub fn run(&mut self, f: impl FnOnce() + 'static) {
        self.0.push(Fx::Run(Box::new(f)));
    }
    /// Close the panel and open a file, folder, address or ms-settings page.
    pub fn open(&mut self, target: impl Into<String>) {
        let t = target.into();
        self.close();
        self.run(move || crate::sys::shell_open(&t));
    }
}

/// One entry a widget adds to the dock item's right-click menu; an empty label is a separator.
pub struct Menu {
    pub label: String,
    pub id: u32,
    pub enabled: bool,
    pub checked: bool,
}
impl Menu {
    pub fn item(label: impl Into<String>, id: u32) -> Menu {
        Menu { label: label.into(), id, enabled: true, checked: false }
    }
    pub fn sep() -> Menu {
        Menu { label: String::new(), id: 0, enabled: true, checked: false }
    }
}

pub trait Widget {
    fn meta(&self) -> &'static Meta;
    /// Once a second while the widget is in the dock.
    fn tick(&mut self, _cx: &mut Cx) {}
    /// The tile is redrawn when this changes.
    fn sig(&mut self) -> String {
        String::new()
    }
    fn draw(&mut self, t: &mut Tile);
    fn rows(&mut self, _cx: &mut Cx) -> Vec<Row> {
        vec![]
    }
    /// true: handled, no popover.
    fn click(&mut self, _cx: &mut Cx) -> bool {
        false
    }
    fn has_panel(&self) -> bool {
        true
    }
    /// true: the open panel repaints every display refresh.
    fn live(&self) -> bool {
        false
    }
    /// true: the tile is redrawn every display refresh.
    fn animating(&self) -> bool {
        false
    }
    /// Switched off: release timers and system state.
    fn removed(&mut self) {}
    fn menu(&mut self) -> Vec<Menu> {
        vec![]
    }
    fn act(&mut self, _id: u32, _cx: &mut Cx) {}
    fn frac(&mut self, _id: u32, _f: f32) {}
    fn prompted(&mut self, _id: u32, _text: String, _cx: &mut Cx) {}
}
