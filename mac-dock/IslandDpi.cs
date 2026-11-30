// One DPI factor for the whole island. Everything is laid out in design units (the 125% layout: fonts at 120 dpi,
// pixel sizes times DesignDs) and drawn through IslandCfg.Scale = user size x monitor DPI / design DPI. So widths, fonts,
// paddings, radii, icons and hit areas stay in proportion at any Windows scaling. Tile size multiplies on top.

using System;
using System.Drawing;

namespace MacDock
{
    static partial class IslandCfg
    {
        public const float DesignDs = 1.25f;
        // DPI factor (1 = 96 dpi) of the monitor that holds the island; updated by IslandForm.Reposition.
        public static float MonitorDpi = Math.Max(1f, Dpi.Of(TopBar.BarScreen()));
        public static float ScaleFor(float monitorDpi) { return Size / 100f * monitorDpi / DesignDs; }
        public static float Scale { get { return ScaleFor(MonitorDpi); } }

        // Point-sized fonts follow the bitmap's resolution (by default the DPI Windows had at sign-in): pin it to the design DPI.
        public static Bitmap TextDpi(Bitmap b) { b.SetResolution(96 * DesignDs, 96 * DesignDs); return b; }
        public static Surface NewSurface(int width, int height) { var s = new Surface(width, height); TextDpi(s.Bitmap); return s; }
    }

    sealed partial class IslandForm
    {
        // Measure, then fit: text wider than its box is drawn smaller about the box's centre. Restore the returned state.
        internal static System.Drawing.Drawing2D.GraphicsState FitText(Graphics g, string text, Font font, RectangleF box)
        {
            var state = g.Save();
            float w = g.MeasureString(text, font, PointF.Empty, StringFormat.GenericTypographic).Width;
            if (w > box.Width && box.Width > 0)
            {
                float k = box.Width / w, cx = box.Left + box.Width / 2, cy = box.Top + box.Height / 2;
                g.TranslateTransform(cx, cy); g.ScaleTransform(k, k); g.TranslateTransform(-cx, -cy);
            }
            return state;
        }
    }
}
