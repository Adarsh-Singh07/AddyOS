// The Dark, Clear and Tinted app icon styles, made from each app's own icon by luminance: the tile's background is
// read from a ring just inside its edge, what differs from it is the glyph, and the glyph is redrawn on a new squircle.
// Each result is made once, at the source's resolution, and remembered while the source bitmap lives.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace MacDock
{
    static class IconGlass
    {
        public const int Default = 0, Dark = 1, Clear = 2, Tinted = 3;

        static ConditionalWeakTable<Bitmap, Bitmap> made = new ConditionalWeakTable<Bitmap, Bitmap>();
        static readonly object gate = new object();
        static int style;
        static Color tint = Color.FromArgb(10, 132, 255);

        public static void Use(int newStyle, Color newTint)
        {
            lock (gate) { style = newStyle; tint = newTint; made = new ConditionalWeakTable<Bitmap, Bitmap>(); }
        }

        public static bool Styled { get { return style != Default; } }

        // The icon to draw in the chosen style; the source itself in the Default style.
        public static Bitmap Of(Bitmap source)
        {
            if (style == Default || source == null) return source;
            lock (gate)
            {
                Bitmap b;
                if (made.TryGetValue(source, out b)) return b;
                try { b = Render(source, style, tint); }
                catch (Exception) { b = source; } // in use on another thread or disposed: draw it as it is
                if (b != source) made.Add(source, b);
                return b;
            }
        }

        // The chosen style for a picture that is redrawn in place (dock widget tiles): not remembered.
        public static Bitmap Fresh(Bitmap source)
        {
            lock (gate) return style == Default ? null : Render(source, style, tint);
        }

        public static Bitmap Render(Bitmap source, int how, Color colour)
        {
            int S = Math.Max(source.Width, source.Height);
            var src = new int[S * S];
            using (var square = new Bitmap(S, S, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(square))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(source, new Rectangle(0, 0, S, S));
                }
                Copy(square, src, false);
            }

            // A full tile (a solid, squarish body, whatever padding is round it) has its own background right inside the
            // edge: it is scaled to fill the squircle. Any other shape is all glyph.
            int minX = S, minY = S, maxX = -1, maxY = -1, solid = 0;
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                    if (((src[y * S + x] >> 24) & 255) > 200)
                    {
                        solid++;
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
            int bw = maxX - minX + 1, bh = maxY - minY + 1;
            bool tile = maxX >= 0 && bw > S / 2 && bw > bh * 0.9f && bh > bw * 0.9f && solid > bw * (float)bh * 0.85f;
            if (tile && (bw < S - 4 || bh < S - 4))
                using (var whole = new Bitmap(S, S, PixelFormat.Format32bppArgb))
                {
                    Copy(whole, src, true);
                    using (var filled = new Bitmap(S, S, PixelFormat.Format32bppArgb))
                    {
                        using (Graphics g = Graphics.FromImage(filled))
                        using (var wrap = new ImageAttributes())
                        {
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            wrap.SetWrapMode(WrapMode.TileFlipXY);
                            g.DrawImage(whole, new Rectangle(1, 1, S - 2, S - 2), minX, minY, bw, bh, GraphicsUnit.Pixel, wrap);
                        }
                        Copy(filled, src, false);
                    }
                }
            int ring = Math.Max(1, (int)(S * 0.08f));

            // The tile's own colour above and below the middle, from just inside both sides; the median ignores artwork there.
            float[] upper = Median(src, S, ring, 0.2f, 0.4f), lower = Median(src, S, ring, 0.6f, 0.8f);

            var layer = new int[S * S];
            float inner = S * 0.062f, radius = S * 0.225f - inner;
            for (int y = 0; y < S; y++)
            {
                // the background of this row: a straight gradient between the two samples
                float t = ((y + 0.5f) / S - 0.3f) / 0.4f;
                float br = Clamp(upper[0] + (lower[0] - upper[0]) * t), bg = Clamp(upper[1] + (lower[1] - upper[1]) * t), bb = Clamp(upper[2] + (lower[2] - upper[2]) * t);
                float bl = Luma(br, bg, bb), bs = Math.Max(br, Math.Max(bg, bb)) - Math.Min(br, Math.Min(bg, bb));
                for (int x = 0; x < S; x++)
                {
                    int p; float a;
                    if (tile)
                    {
                        p = src[y * S + x];
                        a = ((p >> 24) & 255) / 255f * Inside(x + 0.5f, y + 0.5f, inner, S - inner, radius);
                    }
                    else // inset into the middle of the new squircle
                    {
                        float k = 0.68f, sx = (x - S * (1 - k) / 2) / k, sy = (y - S * (1 - k) / 2) / k;
                        if (sx < 0 || sy < 0 || sx > S - 1 || sy > S - 1) continue;
                        p = Sample(src, S, sx, sy);
                        a = ((p >> 24) & 255) / 255f;
                    }
                    if (a <= 0.003f) continue;
                    float r = ((p >> 16) & 255) / 255f, gr = ((p >> 8) & 255) / 255f, b = (p & 255) / 255f, l = Luma(r, gr, b);
                    float contrast = 1;
                    if (tile)
                    {
                        float d = Math.Max(Math.Abs(r - br), Math.Max(Math.Abs(gr - bg), Math.Abs(b - bb)));
                        a *= Smooth(0.06f, 0.26f, d);
                        contrast = Math.Min(1, Math.Abs(l - bl) * 1.6f);
                    }
                    if (a <= 0.003f) continue;
                    if (how == Dark)
                    {
                        float sat = Math.Max(r, Math.Max(gr, b)) - Math.Min(r, Math.Min(gr, b));
                        // White on colour becomes the colour on dark. A pixel between the two keeps its share of white as alpha,
                        // so the glyph's anti-aliased edge stays smooth.
                        float c = tile && bs > 0.25f && bl < 0.9f ? Clamp((l - bl) / (1 - bl)) : 0;
                        if (c > 0 && Math.Abs(r - br - c * (1 - br)) < 0.12f && Math.Abs(gr - bg - c * (1 - bg)) < 0.12f && Math.Abs(b - bb - c * (1 - bb)) < 0.12f)
                        {
                            a = ((p >> 24) & 255) / 255f * Inside(x + 0.5f, y + 0.5f, inner, S - inner, radius) * c;
                            r = br; gr = bg; b = bb; l = bl;
                        }
                        if (l < 0.42f) { float k = (0.62f - l) / (1 - l); r += (1 - r) * k; gr += (1 - gr) * k; b += (1 - b) * k; } // lift what would vanish
                    }
                    else
                    {
                        float v = tile ? 0.55f + 0.45f * contrast : 0.45f + 0.55f * l;
                        if (how == Clear) { r = gr = b = 1; a *= v; }
                        else { float w = Math.Max(0, v - 0.8f) * 1.2f; r = v * (colour.R / 255f * (1 - w) + w); gr = v * (colour.G / 255f * (1 - w) + w); b = v * (colour.B / 255f * (1 - w) + w); }
                    }
                    layer[y * S + x] = ((int)(a * 255 + 0.5f) << 24) | ((int)(r * 255 + 0.5f) << 16) | ((int)(gr * 255 + 0.5f) << 8) | (int)(b * 255 + 0.5f);
                }
            }

            var result = new Bitmap(S, S, PixelFormat.Format32bppPArgb);
            using (var glyph = new Bitmap(S, S, PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(result))
            {
                Copy(glyph, layer, true);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                float edge = Math.Max(1f, S / 128f);
                var rect = new RectangleF(1f, 1f, S - 2, S - 2);
                Color top = how == Clear ? Color.FromArgb(96, 255, 255, 255) : Color.FromArgb(255, 52, 52, 55);
                Color bottom = how == Clear ? Color.FromArgb(54, 255, 255, 255) : Color.FromArgb(255, 20, 20, 22);
                using (GraphicsPath path = Squircle(rect, S * 0.225f))
                using (var fill = new LinearGradientBrush(new RectangleF(0, 0, S, S), top, bottom, 90f))
                    g.FillPath(fill, path);
                g.DrawImage(glyph, new Rectangle(0, 0, S, S));
                using (GraphicsPath path = Squircle(RectangleF.Inflate(rect, -edge / 2, -edge / 2), S * 0.225f - edge / 2))
                using (var light = new LinearGradientBrush(new RectangleF(0, 0, S, S), Color.FromArgb(how == Clear ? 170 : 60, 255, 255, 255), Color.FromArgb(how == Clear ? 70 : 14, 255, 255, 255), 90f))
                using (var rim = new Pen(light, edge))
                    g.DrawPath(rim, path);
            }
            return result;
        }

        static float[] Median(int[] src, int S, int ring, float from, float to)
        {
            var c = new[] { new List<int>(), new List<int>(), new List<int>() };
            for (int y = (int)(S * from); y < (int)(S * to); y++)
                foreach (int p in new[] { src[y * S + ring], src[y * S + S - 1 - ring] })
                    for (int i = 0; i < 3; i++) c[i].Add((p >> (16 - 8 * i)) & 255);
            var m = new float[3];
            for (int i = 0; i < 3; i++) { c[i].Sort(); m[i] = c[i][c[i].Count / 2] / 255f; }
            return m;
        }

        static float Clamp(float v) { return Math.Max(0, Math.Min(1, v)); }

        static GraphicsPath Squircle(RectangleF r, float radius)
        {
            float d = radius * 2;
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // 1 inside the rounded square from lo to hi, 0 outside, a pixel of anti-aliasing between.
        static float Inside(float x, float y, float lo, float hi, float radius)
        {
            float dx = Math.Max(0, Math.Max(lo + radius - x, x - (hi - radius))), dy = Math.Max(0, Math.Max(lo + radius - y, y - (hi - radius)));
            if (x < lo || y < lo || x > hi || y > hi) return 0;
            return Math.Max(0, Math.Min(1, radius - (float)Math.Sqrt(dx * dx + dy * dy) + 0.5f));
        }

        // Bilinear, weighted by alpha so transparent neighbours don't darken the edge.
        static int Sample(int[] src, int S, float x, float y)
        {
            int x0 = (int)x, y0 = (int)y, x1 = Math.Min(S - 1, x0 + 1), y1 = Math.Min(S - 1, y0 + 1);
            float fx = x - x0, fy = y - y0, a = 0, r = 0, g = 0, b = 0;
            for (int i = 0; i < 4; i++)
            {
                int p = src[((i & 2) == 0 ? y0 : y1) * S + ((i & 1) == 0 ? x0 : x1)];
                float w = ((i & 1) == 0 ? 1 - fx : fx) * ((i & 2) == 0 ? 1 - fy : fy) * ((p >> 24) & 255);
                a += w; r += w * ((p >> 16) & 255); g += w * ((p >> 8) & 255); b += w * (p & 255);
            }
            if (a <= 0) return 0;
            return ((int)(a + 0.5f) << 24) | ((int)(r / a + 0.5f) << 16) | ((int)(g / a + 0.5f) << 8) | (int)(b / a + 0.5f);
        }

        static float Luma(float r, float g, float b) { return 0.2126f * r + 0.7152f * g + 0.0722f * b; }
        static float Smooth(float a, float b, float v) { float t = Math.Max(0, Math.Min(1, (v - a) / (b - a))); return t * t * (3 - 2 * t); }

        static void Copy(Bitmap bmp, int[] pixels, bool write)
        {
            BitmapData data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), write ? ImageLockMode.WriteOnly : ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                if (write) Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
                else Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            }
            finally { bmp.UnlockBits(data); }
        }
    }
}
