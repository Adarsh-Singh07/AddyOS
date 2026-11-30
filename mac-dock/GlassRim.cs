// The Liquid Glass rim of iOS 26 around tiles and menus: a faint dark line just outside, a one-pixel specular edge that
// is bright along the top and bottom and fades down the sides, and a soft light just inside it. Drawn into the cached
// panel picture, on the same rounded shape the live blur is clipped to. "Glass rim" in Settings (@glass-rim).

using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace MacDock
{
    static class GlassRim
    {
        public static bool On { get { return SetCfg.GetBool("glass-rim", true); } }

        // "edge" runs along the centres of the outermost pixels (a shape's bounds inset by half a pixel); "scale" is the DPI
        // factor; "outer" is off where there is no room outside the shape (a menu fills its window).
        public static void Draw(Graphics g, RectangleF edge, float radius, float scale, bool outer)
        {
            if (edge.Width < 6 || edge.Height < 6) return;
            float w = Math.Max(1f, (float)Math.Round(scale * 0.8f)); // whole pixels: 1 up to 150%, 2 at 200%
            bool light = Theme.Light;
            GraphicsState state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            if (outer) Stroke(g, edge, radius, -w, w, Color.FromArgb((light ? 46 : 62) * 2 / (int)(w + 1), 0, 0, 0));
            RectangleF line = RectangleF.Inflate(edge, -(w - 1) / 2, -(w - 1) / 2);
            float r = Math.Max(1, radius - (w - 1) / 2);
            // The light inside the edge, then the edge itself on top.
            Light(g, line, r, w * 2, w, light ? 0.07f : 0.05f);
            Light(g, line, r, w, w, light ? 0.20f : 0.15f);
            Light(g, line, r, 0, w, 1f);
            g.Restore(state);
        }

        static void Light(Graphics g, RectangleF line, float radius, float inset, float width, float strength)
        {
            RectangleF s = RectangleF.Inflate(line, -inset, -inset);
            if (s.Width < 2 || s.Height < 2) return;
            float r = Math.Max(1, radius - inset), band = Math.Max(0.06f, Math.Min(0.42f, radius * 0.9f / line.Height));
            bool light = Theme.Light;
            int[] a = light ? new[] { 225, 95, 55, 80, 175 } : new[] { 150, 52, 24, 40, 105 };
            var colors = new Color[a.Length];
            for (int i = 0; i < a.Length; i++) colors[i] = Color.FromArgb(Math.Max(1, (int)(a[i] * strength)), 255, 255, 255);
            // A little taller than the shape, so the gradient never wraps around at the first or last row.
            using (var brush = new LinearGradientBrush(new RectangleF(line.X, line.Y - 1.5f, line.Width, line.Height + 3), Color.White, Color.White, LinearGradientMode.Vertical))
            {
                brush.InterpolationColors = new ColorBlend { Positions = new[] { 0f, band, 0.5f, 1f - band, 1f }, Colors = colors };
                using (var pen = new Pen(brush, width))
                using (GraphicsPath path = Layered.RoundedRect(s, r))
                    g.DrawPath(pen, path);
            }
        }

        static void Stroke(Graphics g, RectangleF edge, float radius, float inset, float width, Color c)
        {
            using (var pen = new Pen(c, width))
            using (GraphicsPath path = Layered.RoundedRect(RectangleF.Inflate(edge, -inset, -inset), radius - inset))
                g.DrawPath(pen, path);
        }
    }
}
