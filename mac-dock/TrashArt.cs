using System.Drawing;
using System.Drawing.Drawing2D;

namespace MacDock
{
    // The macOS 26 Trash: a frosted translucent bin with a rounded rim; crumpled paper peeks out when it is full.
    // All vector, laid out on a 512 grid and drawn at the stored icon size, so it stays crisp at every zoom.
    static class TrashArt
    {
        public static Bitmap Draw(int size, bool full, bool dark)
        {
            var bmp = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.ScaleTransform(size / 512f, size / 512f);

                using (var opening = Opening(64, 44, 384, 78))
                using (var inside = new LinearGradientBrush(new RectangleF(0, 40, 512, 90), C(dark ? 215 : 235, dark ? 38 : 128), C(dark ? 200 : 225, dark ? 66 : 172), 90f))
                using (var backRim = new Pen(dark ? C(235, 150) : C(255, 232), 12f))
                {
                    g.FillPath(inside, opening);
                    g.DrawPath(backRim, opening);
                }

                if (full) Paper(g);

                using (var body = Body())
                {
                    // Frosted wall: thin enough near the top for the paper to show through.
                    using (var wall = new LinearGradientBrush(new RectangleF(0, 80, 512, 396), Color.Black, Color.Black, 90f))
                    {
                        var blend = new ColorBlend(3);
                        blend.Positions = new[] { 0f, 0.55f, 1f };
                        blend.Colors = dark
                            ? new[] { C(full ? 205 : 225, 104), C(220, 82), C(235, 96) }
                            : new[] { C(full ? 215 : 240, 176), C(235, 204), C(250, 236) };
                        wall.InterpolationColors = blend;
                        g.FillPath(wall, body);
                    }
                    var state = g.Save();
                    g.SetClip(body, CombineMode.Intersect);
                    if (full)
                    {
                        Glow(g, 150, 105, 120, 130, Color.FromArgb(dark ? 45 : 55, 240, 200, 40));
                        Glow(g, 235, 120, 140, 190, Color.FromArgb(dark ? 40 : 50, 190, 80, 220));
                        Glow(g, 300, 100, 130, 150, Color.FromArgb(dark ? 55 : 65, 40, 150, 235));
                    }
                    // Curved sides: soft light along both edges.
                    using (var side = new LinearGradientBrush(new RectangleF(64, 0, 384, 512), Color.Black, Color.Black, 0f))
                    {
                        var blend = new ColorBlend(5);
                        blend.Positions = new[] { 0f, 0.16f, 0.5f, 0.84f, 1f };
                        blend.Colors = new[] { C(dark ? 85 : 150, 255), C(0, 255), C(dark ? 14 : 30, 255), C(0, 255), C(dark ? 60 : 120, 255) };
                        side.InterpolationColors = blend;
                        g.FillRectangle(side, 64, 80, 384, 400);
                    }
                    // Thick base.
                    using (var foot = new SolidBrush(C(dark ? 28 : 110, 255))) g.FillRectangle(foot, 64, 436, 384, 40);
                    g.Restore(state);
                    using (var edge = new Pen(dark ? C(90, 215) : C(235, 214), 4f) { LineJoin = LineJoin.Round }) g.DrawPath(edge, body);
                }

                // Front lip of the rim, over the paper and the wall.
                using (var lip = FrontLip(64, 44, 384, 78))
                using (var shade = new Pen(C(dark ? 90 : 55, 0), 7f))
                using (var rim = new Pen(dark ? C(250, 176) : C(255, 238), 13f))
                {
                    rim.StartCap = rim.EndCap = LineCap.Round;
                    var state = g.Save();
                    g.TranslateTransform(0, 9);
                    g.DrawPath(shade, lip);
                    g.Restore(state);
                    g.DrawPath(rim, lip);
                }
            }
            return bmp;
        }

        static Color C(int alpha, int grey) { return Color.FromArgb(alpha, grey, grey, grey); }

        // The rim seen from slightly above: a wide pill with elliptical ends.
        static GraphicsPath Opening(float x, float y, float w, float h)
        {
            var p = new GraphicsPath();
            p.AddArc(x, y, 124, h, 90, 180);
            p.AddArc(x + w - 124, y, 124, h, 270, 180);
            p.CloseFigure();
            return p;
        }

        static GraphicsPath FrontLip(float x, float y, float w, float h)
        {
            var p = new GraphicsPath();
            p.AddArc(x, y, 124, h, 180, -90);
            p.AddArc(x + w - 124, y, 124, h, 90, -90);
            return p;
        }

        static GraphicsPath Body()
        {
            GraphicsPath p = FrontLip(64, 44, 384, 78); // from (64,83) along the front lip to (448,83)
            p.AddLine(448, 83, 408, 432);
            p.AddBezier(408, 432, 404, 458, 382, 474, 354, 474);
            p.AddLine(354, 474, 158, 474);
            p.AddBezier(158, 474, 130, 474, 108, 458, 104, 432);
            p.CloseFigure();
            return p;
        }

        static void Glow(Graphics g, float x, float y, float w, float h, Color c)
        {
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(x, y, w, h);
                using (var b = new PathGradientBrush(path))
                {
                    b.CenterColor = c;
                    b.SurroundColors = new[] { Color.FromArgb(0, c) };
                    g.FillPath(b, path);
                }
            }
        }

        static void Poly(Graphics g, int rgb, params int[] xy)
        {
            var pts = new PointF[xy.Length / 2];
            for (int i = 0; i < pts.Length; i++) pts[i] = new PointF(xy[i * 2], xy[i * 2 + 1]);
            using (var b = new SolidBrush(Color.FromArgb(255, Color.FromArgb(rgb)))) g.FillPolygon(b, pts);
        }

        static void Paper(Graphics g)
        {
            // Crumpled white sheet, left: facets in light greys.
            Poly(g, 0xD9D9D9, 92, 112, 130, 70, 108, 38, 152, 24, 188, 34, 212, 66, 204, 124, 140, 128);
            Poly(g, 0xF4F4F4, 108, 38, 152, 24, 160, 62, 130, 70);
            Poly(g, 0xBDBDBD, 160, 62, 188, 34, 212, 66, 182, 88);
            Poly(g, 0xEDEDED, 130, 70, 182, 88, 150, 120, 92, 112);
            Poly(g, 0xA8A8A8, 182, 88, 212, 66, 204, 124);
            // Yellow wad.
            Poly(g, 0xF2D23A, 188, 126, 198, 74, 226, 62, 238, 78, 262, 70, 274, 126);
            Poly(g, 0xD3AE1C, 226, 62, 238, 78, 228, 126, 214, 96);
            Poly(g, 0xFBE875, 238, 78, 262, 70, 252, 104);
            // Colourful print.
            var sheet = new[] { new PointF(246, 82), new PointF(284, 28), new PointF(380, 62), new PointF(362, 128), new PointF(258, 128) };
            using (var b = new LinearGradientBrush(new RectangleF(244, 26, 140, 106), Color.Black, Color.Black, 55f))
            using (var white = new Pen(Color.White, 6f))
            {
                var blend = new ColorBlend(5);
                blend.Positions = new[] { 0f, 0.3f, 0.52f, 0.74f, 1f };
                blend.Colors = new[] { Color.FromArgb(40, 190, 225), Color.FromArgb(60, 120, 240), Color.FromArgb(215, 70, 190), Color.FromArgb(250, 120, 50), Color.FromArgb(250, 215, 60) };
                b.InterpolationColors = blend;
                g.FillPolygon(b, sheet);
                white.LineJoin = LineJoin.Round;
                g.DrawPolygon(white, sheet);
            }
            // Blue wad, right.
            Poly(g, 0x3FA9E0, 352, 126, 376, 74, 404, 66, 410, 40, 434, 50, 428, 72, 446, 92, 414, 126);
            Poly(g, 0x2284BF, 404, 66, 428, 72, 400, 122, 388, 92);
            Poly(g, 0x7CCBF0, 410, 40, 434, 50, 428, 72, 404, 66);
        }
    }
}
