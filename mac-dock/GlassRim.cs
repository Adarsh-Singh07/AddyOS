// The Liquid Glass rim around tiles, panels and menus, read off iOS 26 screenshots pixel by pixel: bright just inside the
// top and bottom edges, gone toward the left and right sides, and in light mode a thin dark line outside the sides.
// Computed once per shape and size, on the same rounded shape the live blur is clipped to. "Glass rim" in Settings (@glass-rim).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace MacDock
{
    static class GlassRim
    {
        public static bool On { get { return SetCfg.GetBool("glass-rim", true); } }

        public const float Soft = 0.35f; // strength on menus and the expanded Island

        // White strength by depth inside the edge, in pixels of the screenshot it was measured on, which has "Per" of them
        // to one of our logical pixels.
        static readonly double[] DarkDepth = { .5, 1.5, 2.5, 3.5, 5.5, 7.5, 9.5, 12, 18 };
        static readonly double[] DarkWhite = { .65, .47, .32, .12, .085, .048, .035, .02, 0 };
        static readonly double[] LightDepth = { .5, 1.5, 2.5, 3.5, 4.5, 5.5, 7.5, 9.5, 13.5, 20, 30 };
        static readonly double[] LightWhite = { .97, .78, .36, .19, .18, .145, .11, .075, .035, .015, 0 };
        const double DarkPer = 3.42, LightPer = 3.14;
        // By degrees away from straight up or down: the white rim, and (light mode) the dark line outside.
        static readonly double[] Angle = { 0, 30, 60, 90 };
        static readonly double[] DarkTurn = { 1, .40, .16, 0 };
        static readonly double[] LightTurn = { 1, .50, .17, .04 };
        static readonly double[] LightLine = { .19, .13, .50, .66 };

        static readonly Dictionary<string, Bitmap> cache = new Dictionary<string, Bitmap>();
        static long cached;

        // "edge" runs along the centres of the outermost pixels (a shape's bounds inset by half a pixel); "scale" is the DPI
        // factor; "outer" is off where there is no room outside the shape (a menu fills its window). "light" is the theme
        // unless the surface is always dark; "opacity" fades the whole rim.
        public static void Draw(Graphics g, RectangleF edge, float radius, float scale, bool outer, bool? light = null, float opacity = 1f)
        {
            if (edge.Width < 6 || edge.Height < 6 || opacity <= 0.01f) return;
            int w = (int)Math.Round(edge.Width + 1), h = (int)Math.Round(edge.Height + 1);
            float r = Math.Max(1f, Math.Min((float)Math.Round(radius * 2) / 2, Math.Min(w, h) / 2f));
            bool bright = light ?? Theme.Light;
            GraphicsState state = g.Save();
            using (Matrix m = g.Transform)
            {
                float[] t = m.Elements;
                if (t[1] == 0 && t[2] == 0 && t[0] > 0 && !m.IsIdentity) // scaled or moved: computed and drawn in device pixels
                {
                    var box = new RectangleF((edge.X - 0.5f) * t[0] + t[4], (edge.Y - 0.5f) * t[3] + t[5], (edge.Width + 1) * t[0], (edge.Height + 1) * t[3]);
                    edge = RectangleF.Inflate(box, -0.5f, -0.5f);
                    radius *= t[0]; scale *= t[0];
                    w = (int)Math.Round(box.Width); h = (int)Math.Round(box.Height);
                    r = Math.Max(1f, Math.Min((float)Math.Round(radius * 2) / 2, Math.Min(w, h) / 2f));
                    g.ResetTransform();
                }
            }
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            lock (cache)
            {
                string key = w + "x" + h + " " + r + " " + scale + (bright ? " l" : " d") + (outer ? "o" : "");
                Bitmap rim;
                if (!cache.TryGetValue(key, out rim))
                {
                    if (cached > 12000000 || cache.Count > 96)
                    {
                        foreach (Bitmap old in cache.Values) old.Dispose();
                        cache.Clear(); cached = 0;
                    }
                    cache[key] = rim = Paint(w, h, r, Math.Max(0.5f, scale), bright, outer);
                    cached += 4L * rim.Width * rim.Height;
                }
                var to = new Rectangle((int)Math.Round(edge.X - 0.5f) - 1, (int)Math.Round(edge.Y - 0.5f) - 1, rim.Width, rim.Height);
                if (opacity >= 0.99f) g.DrawImage(rim, to);
                else using (var faded = new ImageAttributes())
                {
                    faded.SetColorMatrix(new ColorMatrix { Matrix33 = opacity });
                    g.DrawImage(rim, to, 0, 0, rim.Width, rim.Height, GraphicsUnit.Pixel, faded);
                }
            }
            g.Restore(state);
        }

        // For a surface that is dark in both themes, by its bounds. False when the rim is switched off: draw the plain edge.
        public static bool Around(Graphics g, RectangleF bounds, float radius, float opacity = 1f, float scale = 1f)
        {
            if (!On) return false;
            Draw(g, RectangleF.Inflate(bounds, -0.5f, -0.5f), radius, scale, false, false, opacity);
            return true;
        }

        static double Along(double[] x, double[] y, double v)
        {
            if (v <= x[0]) return y[0];
            for (int i = 1; i < x.Length; i++) if (v <= x[i]) return y[i - 1] + (y[i] - y[i - 1]) * (v - x[i - 1]) / (x[i] - x[i - 1]);
            return y[y.Length - 1];
        }

        static unsafe void Mirror(BitmapData d, int x, int y, int bw, int bh, int argb)
        {
            byte* top = (byte*)d.Scan0 + y * d.Stride, low = (byte*)d.Scan0 + (bh - 1 - y) * d.Stride;
            ((int*)top)[x] = ((int*)top)[bw - 1 - x] = ((int*)low)[x] = ((int*)low)[bw - 1 - x] = argb;
        }

        // The rim of a w x h shape with one spare pixel around it. All four quarters are alike, so one is computed.
        static unsafe Bitmap Paint(int w, int h, float radius, float scale, bool light, bool outer)
        {
            double[] depth = light ? LightDepth : DarkDepth, white = light ? LightWhite : DarkWhite, turn = light ? LightTurn : DarkTurn;
            double per = (light ? LightPer : DarkPer) / scale, reach = depth[depth.Length - 1] / per + 1;
            double hw = w / 2.0 - radius, hh = h / 2.0 - radius;
            int bw = w + 2, bh = h + 2;
            var bmp = new Bitmap(bw, bh, PixelFormat.Format32bppPArgb);
            BitmapData d = bmp.LockBits(new Rectangle(0, 0, bw, bh), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try
            {
                for (int y = 0; y < (bh + 1) / 2; y++)
                {
                    int flat = int.MinValue; // the straight middle of a row is one value, computed once
                    for (int x = 0; x < (bw + 1) / 2; x++)
                    {
                        double mx = Math.Abs(x + .5 - bw / 2.0) - hw, my = Math.Abs(y + .5 - bh / 2.0) - hh;
                        double far = mx > 0 && my > 0 ? Math.Sqrt(mx * mx + my * my) - radius : Math.Max(mx, my) - radius;
                        if (far < -reach || far > 1.5) continue;
                        bool straight = mx < -reach - 1;
                        if (straight && flat != int.MinValue) { Mirror(d, x, y, bw, bh, flat); continue; }
                        double lit = 0, line = 0;
                        for (int j = 0; j < 4; j++)
                            for (int i = 0; i < 4; i++)
                            {
                                double ax = Math.Abs(x + (i + .5) / 4 - bw / 2.0) - hw, ay = Math.Abs(y + (j + .5) / 4 - bh / 2.0) - hh;
                                double qx = Math.Max(0, ax), qy = Math.Max(0, ay), len = Math.Sqrt(qx * qx + qy * qy);
                                double outside = len > 0 ? len - radius : Math.Max(ax, ay) - radius;
                                double angle = len > 0 ? Math.Atan2(qx, qy) * 180 / Math.PI : ax > ay ? 90 : 0;
                                if (outside <= 0) lit += Along(depth, white, -outside * per) * Along(Angle, turn, angle);
                                else if (light && outer && outside * per <= 1.5) line += Along(Angle, LightLine, angle);
                            }
                        int v = (int)Math.Round(lit * 255 / 16), a = Math.Min(255, v + (int)Math.Round(line * 255 / 16));
                        int argb = (a << 24) | (v << 16) | (v << 8) | v;
                        if (straight) flat = argb;
                        Mirror(d, x, y, bw, bh, argb);
                    }
                }
            }
            finally { bmp.UnlockBits(d); }
            return bmp;
        }
    }
}
