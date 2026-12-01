// The Island over the live blur: its black shell turns into dark glass as it opens. With the custom glass (or while
// closed) it stays solid black.

using System;
using System.Drawing;
using System.Windows.Forms;

namespace MacDock
{
    static class IslandGlass
    {
        public const byte Floor = 176; // alpha of the black shell when fully open

        // "pill" and "radius" are in canvas units, "us" the canvas-to-pixel scale, "open" 0 (closed) to 1.
        public static void Apply(Control host, Surface surface, RectangleF pill, float radius, double open, float us)
        {
            float k = LiveBlur.On && !double.IsNaN(open) ? (float)Math.Max(0, Math.Min(1, open)) : 0;
            surface.GlassBase = k > 0.01f ? (byte)Math.Round(255 - (255 - Floor) * k) : (byte)0;
            if (surface.GlassBase == 0) { LiveBlur.Set(host); return; }
            var px = new RectangleF(pill.X * us, pill.Y * us, pill.Width * us, pill.Height * us);
            LiveBlur.Set(host, new GlassShape(RectangleF.Inflate(px, -1f, -1f), radius * us - 1));
        }
    }
}
