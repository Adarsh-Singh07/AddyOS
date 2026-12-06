// Addy's light: a thin, bending streak of white fringed with blue and amber, carried in a glass drop. Original drawing
// in the manner of iOS 27, used by the island's Addy, its card and the menu bar icon.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;

namespace AddyOS
{
    static class AddyBranding
    {
        static readonly object gate = new object();
        static Bitmap iconBmp, logoLightBmp, logoDarkBmp;

        static Bitmap LoadRes(string name)
        {
            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                {
                    if (s == null) return null;
                    using (var raw = new Bitmap(s))
                        return new Bitmap(raw);
                }
            }
            catch { return null; }
        }

        public static Bitmap IconBitmap()
        {
            lock (gate)
            {
                if (iconBmp == null) iconBmp = LoadRes("addy-icon.png");
                return iconBmp;
            }
        }

        public static Bitmap LogoBitmap(bool darkTheme)
        {
            lock (gate)
            {
                if (darkTheme)
                {
                    if (logoDarkBmp == null) logoDarkBmp = LoadRes("addy-logo-dark.png");
                    return logoDarkBmp ?? IconBitmap();
                }
                if (logoLightBmp == null) logoLightBmp = LoadRes("addy-logo.png");
                return logoLightBmp ?? IconBitmap();
            }
        }
    }
    static class AddyOrb
    {
        // The small round form (menu bar icon, island card): t picks the streak's pose.
        public static void Draw(Graphics g, float cx, float cy, float d, double t, float amp, int a)
        {
            var ball = new RectangleF(cx - d / 2, cy - d / 2, d, d);
            using (var glass = new LinearGradientBrush(RectangleF.Inflate(ball, 1, 1), Color.FromArgb(a, 4, 4, 8), Color.FromArgb(a, 52, 52, 66), 90f))
                g.FillEllipse(glass, ball);
            var state = g.Save();
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(ball);
                g.SetClip(path, CombineMode.Intersect);
                Streak(g, cx, cy + d * 0.03f, d * 0.94f, d * (d < 24 ? 0.13f : 0.07f), d * 0.07f, t, a / 255f);
            }
            g.Restore(state);
            using (var rim = new Pen(Color.FromArgb(a * 110 / 255, 255, 255, 255), Math.Max(1, d / 60))) g.DrawEllipse(rim, ball);
        }

        // width: end to end; thick: half the core's thickness at the middle; bend: how far it waves; shown: 0..1.
        public static void Streak(Graphics g, float cx, float cy, float width, float thick, float bend, double t, float shown)
        {
            if (shown <= 0.01f || width < 2) return;
            float swap = (float)Math.Sin(t * 1.7); // the colour fringes trade sides as it turns
            // soft to sharp: halos and colour fringes, blurred, then the white core on top
            if (width < 60) Soft(g, cx, cy, width, thick, bend, t, shown, swap);
            else
            {
                // drawn small and stretched back: a cheap, even blur
                const float Shrink = 6;
                float high = thick * 14 + bend * 4;
                int w = (int)(width * 1.2f / Shrink) + 2, h = (int)(high / Shrink) + 2;
                if (blur == null || blur.Width < w || blur.Height < h)
                {
                    int bw = Math.Max(w, blur == null ? 0 : blur.Width), bh = Math.Max(h, blur == null ? 0 : blur.Height);
                    if (blur != null) blur.Dispose();
                    blur = new Bitmap(bw, bh, PixelFormat.Format32bppPArgb);
                }
                using (Graphics small = Graphics.FromImage(blur))
                {
                    small.Clear(Color.Transparent);
                    small.SmoothingMode = SmoothingMode.AntiAlias;
                    small.TranslateTransform(w / 2f, h / 2f);
                    small.ScaleTransform(1 / Shrink, 1 / Shrink);
                    Soft(small, 0, 0, width, thick, bend, t, shown, swap);
                }
                var state = g.Save();
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(blur, new RectangleF(cx - w * Shrink / 2, cy - h * Shrink / 2, w * Shrink, h * Shrink), new RectangleF(0, 0, w, h), GraphicsUnit.Pixel);
                g.Restore(state);
            }
            Ribbon(g, cx, cy, width * 0.74f, thick * 0.95f, bend, t, Color.FromArgb((int)(70 * shown), 255, 255, 255));
            Ribbon(g, cx, cy, width * 0.66f, thick * 0.65f, bend, t, Color.FromArgb((int)(120 * shown), 255, 255, 255));
            Ribbon(g, cx, cy, width * 0.56f, thick * 0.42f, bend, t, Color.FromArgb((int)(240 * shown), 255, 255, 255));
        }

        static Bitmap blur; // reused for every frame; the island and menu bar share one UI thread

        static void Soft(Graphics g, float cx, float cy, float width, float thick, float bend, double t, float shown, float swap)
        {
            Ribbon(g, cx, cy, width, thick * 5f, bend, t, Color.FromArgb((int)(24 * shown), 190, 205, 255));
            Ribbon(g, cx, cy, width * 0.97f, thick * 2.8f, bend, t, Color.FromArgb((int)(40 * shown), 215, 220, 255));
            for (int i = 2; i >= 1; i--)
            {
                Ribbon(g, cx - width * 0.03f, cy - thick * 0.8f * swap * i / 1.3f, width * 0.92f, thick * (0.6f + 0.55f * i), bend, t + 0.12, Color.FromArgb((int)((165 - 55 * i) * shown), 60, 140, 255));
                Ribbon(g, cx + width * 0.03f, cy + thick * 0.8f * swap * i / 1.3f, width * 0.92f, thick * (0.6f + 0.55f * i), bend, t - 0.12, Color.FromArgb((int)((165 - 55 * i) * shown), 255, 150, 60));
            }
            Ribbon(g, cx, cy, width * 0.8f, thick * 1.3f, bend, t, Color.FromArgb((int)(150 * shown), 255, 255, 255));
        }

        static void Ribbon(Graphics g, float cx, float cy, float width, float thick, float bend, double t, Color c)
        {
            const int N = 36;
            var points = new PointF[N * 2 + 2];
            double tilt = Math.Sin(t * 1.35);
            for (int k = 0; k <= N; k++)
            {
                double u = k / (double)N, bell = Math.Pow(Math.Sin(Math.PI * u), 1.6);
                float x = cx - width / 2 + (float)u * width;
                float y = cy + bend * (float)((u - 0.5) * 1.1 * tilt + 0.75 * bell * Math.Sin(u * 3.9 + t * 2.3) + 0.35 * bell * Math.Sin(u * 7.1 - t * 3.4));
                float half = thick * (float)(bell * (0.8 + 0.2 * Math.Sin(u * 5 + t * 2.9)));
                points[k] = new PointF(x, y - half);
                points[N * 2 + 1 - k] = new PointF(x, y + half);
            }
            using (var b = new SolidBrush(c)) g.FillPolygon(b, points);
        }
    }
}
