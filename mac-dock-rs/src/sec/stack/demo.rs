//! Placeholder tiles to exercise the stack before the other sections deliver their cards. Only present when the
//! MACDOCK_STACK_DEMO environment variable is set.
use crate::ext::*;
use crate::gfx::*;

struct Demo {
    id: &'static str,
    title: &'static str,
    clicks: u32,
}
impl Card for Demo {
    fn id(&self) -> &'static str {
        self.id
    }
    fn title(&self) -> String {
        self.title.into()
    }
    fn draw(&mut self, g: &mut Gfx, r: (f32, f32, f32, f32), size: TileSize, ctx: &CardCtx) {
        let s = ctx.s;
        g.fill_circle(r.0 + 32.0 * s, r.1 + r.3 / 2.0, 16.0 * s, ctx.accent);
        g.text(self.title, r.0 + 60.0 * s, r.1 + r.3 / 2.0 - 22.0 * s, r.2 - 70.0 * s, 22.0 * s, 15.0 * s, true, 0, true, false, 0xFFFFFFFF);
        g.text(&format!("Demo tile  {:?}  clicks {}", size, self.clicks), r.0 + 60.0 * s, r.1 + r.3 / 2.0 + 2.0 * s, r.2 - 70.0 * s, 20.0 * s, 12.0 * s, false, 0, true, false, 0x96FFFFFF);
    }
    fn click(&mut self, _x: f32, _y: f32, _r: (f32, f32, f32, f32), _size: TileSize) -> bool {
        self.clicks += 1;
        true
    }
}

pub fn cards() -> Vec<Box<dyn Card>> {
    if std::env::var_os("MACDOCK_STACK_DEMO").is_none() {
        return vec![];
    }
    [("media", "Now Playing"), ("tools", "Tools"), ("calendar", "Calendar"), ("weather", "Weather"), ("controls", "Controls"), ("note", "Quick Note"), ("converter", "Unit converter"), ("photo", "Wallpaper"), ("tips", "Tips")]
        .into_iter()
        .map(|(id, title)| Box::new(Demo { id, title, clicks: 0 }) as Box<dyn Card>)
        .collect()
}
