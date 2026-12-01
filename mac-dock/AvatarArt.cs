// Original vector artwork for profile pictures, drawn in a 100 x 100 space: SF-style symbols and illustrations.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;

namespace MacDock
{
    static class AvatarArt
    {
        public const int Symbols = 11, Illustrations = 12;

        static Color Rgb(int v) { return Color.FromArgb(unchecked((int)0xFF000000) | v); }

        // Two background colours each: fox, panda, cat, owl, penguin, frog, flower, mountain, planet, balloon, cactus, guitar
        static readonly int[] Back =
        {
            0x8FD3F4, 0x4FA3E0, 0xB8E986, 0x4CAF72, 0xFFC3A0, 0xFF7E8A, 0x5B5FC7, 0x2C2A5E, 0xA8E6FF, 0x3D8BD4, 0xFFE29A, 0xF7B733,
            0xA1C4FD, 0x6A82FB, 0xFFB88C, 0xDE6262, 0x302B63, 0x0F0C29, 0x89D4FF, 0x4A90E2, 0xFFD3A5, 0xFD8A6B, 0x7F7FD5, 0x5B4B9E
        };
        public static Color[] Background(int n) { return new[] { Rgb(Back[n * 2]), Rgb(Back[n * 2 + 1]) }; }

        static void E(Graphics g, int c, float x, float y, float w, float h) { using (var b = new SolidBrush(Rgb(c))) g.FillEllipse(b, x, y, w, h); }
        static void P(Graphics g, int c, params float[] v)
        {
            var pts = Enumerable.Range(0, v.Length / 2).Select(i => new PointF(v[2 * i], v[2 * i + 1])).ToArray();
            using (var b = new SolidBrush(Rgb(c)))
            using (var pen = new Pen(b, 3f) { LineJoin = LineJoin.Round }) { g.FillPolygon(b, pts); g.DrawPolygon(pen, pts); }
        }
        static void R(Graphics g, int c, float x, float y, float w, float h, float r)
        {
            using (var p = SetUi.Round(new RectangleF(x, y, w, h), r))
            using (var b = new SolidBrush(Rgb(c))) g.FillPath(b, p);
        }
        static Pen Stroke(int c, float w) { return new Pen(Rgb(c), w) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }; }
        static void Eyes(Graphics g, float lx, float rx, float y, float d)
        {
            foreach (float x in new[] { lx, rx })
            {
                E(g, 0x22181C, x - d / 2, y - d / 2, d, d);
                E(g, 0xFFFFFF, x - d * 0.05f, y - d * 0.34f, d * 0.34f, d * 0.34f);
            }
        }

        public static void Illustration(Graphics g, int n)
        {
            switch (n)
            {
                case 0: // fox
                    P(g, 0xE8702A, 20, 16, 43, 34, 24, 52); P(g, 0xE8702A, 80, 16, 57, 34, 76, 52);
                    P(g, 0x5A2A18, 25, 25, 36, 35, 27, 42); P(g, 0x5A2A18, 75, 25, 64, 35, 73, 42);
                    P(g, 0xF58634, 30, 33, 70, 33, 84, 56, 50, 82, 16, 56);
                    P(g, 0xFFF3E6, 16, 56, 37, 55, 50, 66, 63, 55, 84, 56, 50, 82);
                    Eyes(g, 36, 64, 49, 8); E(g, 0x22181C, 44, 73, 12, 9);
                    break;
                case 1: // panda
                    E(g, 0x26262A, 17, 18, 24, 24); E(g, 0x26262A, 59, 18, 24, 24);
                    E(g, 0xFFFFFF, 18, 24, 64, 60);
                    E(g, 0x26262A, 27, 41, 20, 23); E(g, 0x26262A, 53, 41, 20, 23);
                    E(g, 0xFFFFFF, 34, 47, 9, 9); E(g, 0xFFFFFF, 57, 47, 9, 9); Eyes(g, 39, 61, 52, 6);
                    E(g, 0x26262A, 43, 63, 14, 9);
                    using (var p = Stroke(0x26262A, 2.4f)) { g.DrawArc(p, 42, 66, 8, 9, 10, 150); g.DrawArc(p, 50, 66, 8, 9, 20, 150); }
                    break;
                case 2: // cat
                    P(g, 0x8E8E9A, 21, 17, 45, 33, 22, 52); P(g, 0x8E8E9A, 79, 17, 55, 33, 78, 52);
                    P(g, 0xFF9DB0, 26, 26, 37, 34, 27, 43); P(g, 0xFF9DB0, 74, 26, 63, 34, 73, 43);
                    E(g, 0xA4A4B0, 18, 28, 64, 56); E(g, 0xF4F4F7, 33, 57, 34, 24);
                    E(g, 0xC9F04D, 29, 42, 15, 16); E(g, 0xC9F04D, 56, 42, 15, 16); E(g, 0x22181C, 34, 43, 5, 14); E(g, 0x22181C, 61, 43, 5, 14);
                    P(g, 0xFF7D96, 46, 62, 54, 62, 50, 66);
                    using (var p = Stroke(0x55555F, 1.6f))
                    {
                        g.DrawArc(p, 42, 63, 8, 9, 0, 160); g.DrawArc(p, 50, 63, 8, 9, 20, 160);
                        foreach (int s in new[] { -1, 1 }) for (int i = 0; i < 3; i++) g.DrawLine(p, 50 + s * 17, 65 + i * 4, 50 + s * 37, 61 + i * 7);
                    }
                    break;
                case 3: // owl
                    P(g, 0x8A5A34, 22, 18, 42, 28, 24, 40); P(g, 0x8A5A34, 78, 18, 58, 28, 76, 40);
                    E(g, 0x9C6B42, 20, 22, 60, 72); E(g, 0xE9CBA0, 31, 54, 38, 40);
                    E(g, 0xFFF6E5, 23, 31, 28, 28); E(g, 0xFFF6E5, 49, 31, 28, 28);
                    E(g, 0xFFB52E, 29, 37, 17, 17); E(g, 0xFFB52E, 54, 37, 17, 17); Eyes(g, 37.5f, 62.5f, 45.5f, 11);
                    P(g, 0xF28C28, 44, 55, 56, 55, 50, 66);
                    using (var p = Stroke(0xB98B5E, 2.2f)) foreach (var a in new[] { new[] { 37, 68 }, new[] { 47, 72 }, new[] { 57, 68 }, new[] { 42, 80 }, new[] { 52, 80 } }) g.DrawArc(p, a[0], a[1], 7, 6, 10, 160);
                    break;
                case 4: // penguin
                    E(g, 0x22304A, 19, 17, 62, 84);
                    E(g, 0xFFFFFF, 27, 32, 27, 34); E(g, 0xFFFFFF, 46, 32, 27, 34); E(g, 0xFFFFFF, 28, 47, 44, 52);
                    Eyes(g, 40, 60, 46, 8); P(g, 0xFF9F1C, 41, 55, 59, 55, 50, 66);
                    E(g, 0xFFB3C1, 29, 55, 9, 6); E(g, 0xFFB3C1, 62, 55, 9, 6);
                    break;
                case 5: // frog
                    E(g, 0x4CB944, 22, 20, 28, 28); E(g, 0x4CB944, 50, 20, 28, 28); E(g, 0x5CCB52, 15, 34, 70, 48);
                    E(g, 0xFFFFFF, 26, 24, 20, 20); E(g, 0xFFFFFF, 54, 24, 20, 20); Eyes(g, 36, 64, 34, 11);
                    E(g, 0x2E7D32, 43, 49, 3, 4); E(g, 0x2E7D32, 54, 49, 3, 4);
                    using (var p = Stroke(0x1F5E24, 3f)) g.DrawArc(p, 30, 44, 40, 25, 25, 130);
                    E(g, 0xFF8FA3, 23, 56, 10, 7); E(g, 0xFF8FA3, 67, 56, 10, 7);
                    break;
                case 6: // flower
                    using (var p = Stroke(0x2F8F4E, 5f)) g.DrawBezier(p, 50, 52, 46, 68, 54, 80, 50, 104);
                    E(g, 0x3FAE63, 52, 74, 24, 12); E(g, 0x3FAE63, 25, 81, 24, 12);
                    for (int i = 0; i < 8; i++)
                    {
                        var s = g.Save(); g.TranslateTransform(50, 44); g.RotateTransform(i * 45);
                        E(g, i % 2 == 0 ? 0xFFFFFF : 0xFFEAF2, -9, -32, 18, 28); g.Restore(s);
                    }
                    E(g, 0xFFC531, 38, 32, 24, 24); E(g, 0xF59E0B, 44, 38, 12, 12);
                    break;
                case 7: // mountain at sunset
                    E(g, 0xFFE08A, 56, 18, 26, 26);
                    P(g, 0x7B4B94, -4, 82, 34, 35, 66, 82);
                    P(g, 0x4B3A78, 24, 86, 66, 43, 104, 86);
                    P(g, 0xFFFFFF, 34, 35, 43, 48, 37, 46, 33, 51, 29, 46, 24, 48);
                    P(g, 0xEDE7F6, 66, 43, 75, 53, 69, 52, 65, 56, 58, 52);
                    P(g, 0x2D2350, -4, 80, 30, 72, 62, 81, 104, 74, 104, 104, -4, 104);
                    break;
                case 8: // ringed planet
                    foreach (var a in new[] { new[] { 18, 22, 3 }, new[] { 76, 18, 4 }, new[] { 84, 66, 3 }, new[] { 26, 78, 4 }, new[] { 50, 12, 2 }, new[] { 12, 50, 2 } }) E(g, 0xFFFFFF, a[0], a[1], a[2], a[2]);
                    var st = g.Save(); g.TranslateTransform(50, 50); g.RotateTransform(-20);
                    using (var p = Stroke(0xE9B872, 5f)) g.DrawArc(p, -40, -11, 80, 22, 180, 180);
                    E(g, 0xFF8A5B, -24, -24, 48, 48);
                    using (var p = Stroke(0xFFB088, 5f)) { g.DrawArc(p, -21, -22, 42, 22, 30, 120); g.DrawArc(p, -17, -4, 34, 18, 35, 110); }
                    using (var p = Stroke(0xFFD89B, 5f)) g.DrawArc(p, -40, -11, 80, 22, 0, 180);
                    g.Restore(st);
                    break;
                case 9: // hot-air balloon
                    E(g, 0xFFFFFF, 8, 58, 28, 12); E(g, 0xFFFFFF, 18, 52, 18, 16); E(g, 0xFFFFFF, 70, 26, 22, 10);
                    E(g, 0xFF5A5F, 23, 11, 54, 56); E(g, 0xFFC845, 34, 11, 32, 56); E(g, 0xFFFFFF, 44, 11, 12, 56);
                    P(g, 0xFF5A5F, 33, 58, 67, 58, 56, 69, 44, 69);
                    using (var p = Stroke(0x6B4226, 1.6f)) { g.DrawLine(p, 44, 69, 44, 76); g.DrawLine(p, 56, 69, 56, 76); }
                    R(g, 0x9A6233, 41, 75, 18, 13, 3);
                    break;
                case 10: // cactus
                    using (var p = Stroke(0x2F9E6A, 11f)) { g.DrawLines(p, new[] { new Point(42, 52), new Point(27, 52), new Point(27, 37) }); g.DrawLines(p, new[] { new Point(58, 61), new Point(73, 61), new Point(73, 46) }); }
                    R(g, 0x38B27A, 39, 20, 22, 60, 11);
                    using (var p = Stroke(0x86D9AE, 1.8f)) { g.DrawLine(p, 46, 29, 46, 68); g.DrawLine(p, 54, 29, 54, 68); }
                    E(g, 0xFF5C8A, 43, 14, 14, 11);
                    P(g, 0xC8553D, 31, 76, 69, 76, 63, 95, 37, 95); R(g, 0xE06A4E, 28, 71, 44, 9, 3);
                    break;
                default: // guitar
                    var sg = g.Save(); g.TranslateTransform(50, 50); g.RotateTransform(40);
                    R(g, 0x4A2C1D, -4, -43, 8, 46, 2); R(g, 0x2E1B12, -7, -49, 14, 13, 4);
                    E(g, 0xF2A33C, -18, -11, 36, 32); E(g, 0xF2A33C, -25, 5, 50, 40);
                    E(g, 0x3B2316, -9, 3, 18, 18); R(g, 0x4A2C1D, -11, 29, 22, 5, 2);
                    using (var p = Stroke(0xFFF4D6, 0.9f)) for (int i = -1; i <= 1; i++) g.DrawLine(p, i * 2.2f, -40, i * 2.2f, 31);
                    g.Restore(sg);
                    break;
            }
        }

        // White symbols: 1 star, 2 heart, 3 sun, 4 moon, 5 note, 6 bolt, 7 flower, 8 cup, 9 knight, 10 anchor, 11 smile.
        public static void Symbol(Graphics g, int n)
        {
            const int W = 0xFFFFFF;
            using (var pen = Stroke(W, 5.5f))
            switch (n)
            {
                case 1:
                    P(g, W, Enumerable.Range(0, 10).SelectMany(i => { double a = Math.PI * (i / 5.0 - 0.5), r = i % 2 == 0 ? 29 : 12.5; return new[] { (float)(50 + r * Math.Cos(a)), (float)(52 + r * Math.Sin(a)) }; }).ToArray());
                    break;
                case 2:
                    using (var p = new GraphicsPath())
                    {
                        p.AddBezier(50, 75, 27, 60, 23, 50, 23, 40); p.AddBezier(23, 40, 23, 25, 43, 21, 50, 36);
                        p.AddBezier(50, 36, 57, 21, 77, 25, 77, 40); p.AddBezier(77, 40, 77, 50, 73, 60, 50, 75);
                        g.FillPath(Brushes.White, p);
                    }
                    break;
                case 3:
                    E(g, W, 36, 36, 28, 28);
                    for (int i = 0; i < 8; i++) { double a = Math.PI * i / 4; float c = (float)Math.Cos(a), s = (float)Math.Sin(a); g.DrawLine(pen, 50 + 21 * c, 50 + 21 * s, 50 + 28 * c, 50 + 28 * s); }
                    break;
                case 4:
                    using (var p = new GraphicsPath())
                    {
                        p.AddBezier(47, 23, 7, 30, 15, 80, 50, 78);
                        p.AddBezier(50, 78, 63, 78, 73, 71, 77, 60);
                        p.AddBezier(77, 60, 52, 68, 34, 47, 47, 23);
                        p.CloseFigure(); g.FillPath(Brushes.White, p);
                    }
                    break;
                case 5:
                    E(g, W, 27, 61, 20, 16); E(g, W, 56, 54, 20, 16);
                    g.DrawLine(pen, 44, 68, 44, 31); g.DrawLine(pen, 73, 61, 73, 24);
                    P(g, W, 42, 28, 75.5f, 21, 75.5f, 32, 42, 39);
                    break;
                case 6: P(g, W, 55, 20, 29, 55, 47, 55, 43, 80, 71, 43, 52, 43); break;
                case 7:
                    for (int i = 0; i < 6; i++) { var s = g.Save(); g.TranslateTransform(50, 50); g.RotateTransform(i * 60); E(g, W, -9, -29, 18, 20); g.Restore(s); }
                    E(g, W, 43, 43, 14, 14);
                    break;
                case 8:
                    using (var p = new GraphicsPath()) { p.AddLine(28, 43, 64, 43); p.AddBezier(64, 43, 64, 82, 28, 82, 28, 43); p.CloseFigure(); g.FillPath(Brushes.White, p); }
                    g.DrawArc(pen, 55, 46, 20, 17, 270, 180); g.DrawLine(pen, 27, 77, 67, 77);
                    using (var p = Stroke(W, 4f)) foreach (int x in new[] { 38, 52 }) g.DrawBezier(p, x, 35, x - 6, 30, x + 6, 27, x, 21);
                    break;
                case 9:
                    P(g, W, 36, 68, 39, 55, 49, 46, 36, 51, 29, 45, 41, 31, 47, 29, 48, 21, 56, 28, 68, 37, 70, 52, 64, 68);
                    R(g, W, 29, 71, 42, 8, 4);
                    break;
                case 10:
                    g.DrawEllipse(pen, 43, 20, 14, 14); g.DrawLine(pen, 50, 34, 50, 77); g.DrawLine(pen, 39, 44, 61, 44);
                    g.DrawArc(pen, 25, 31, 50, 46, 15, 150);
                    g.DrawLines(pen, new[] { new Point(23, 63), new Point(27, 58), new Point(34, 61) }); g.DrawLines(pen, new[] { new Point(77, 63), new Point(73, 58), new Point(66, 61) });
                    break;
                default:
                    g.DrawEllipse(pen, 22, 22, 56, 56); E(g, W, 36, 39, 8, 10); E(g, W, 56, 39, 8, 10);
                    g.DrawArc(pen, 34, 37, 32, 28, 35, 110);
                    break;
            }
        }

        // "--avatar-shot <png>": every drawn picture on one sheet (rows: monogram, symbols, illustrations, memoji, emoji).
        public static int Shot(string file)
        {
            try
            {
                string[][] rows = { Avatars.MonogramIds(), Avatars.SymbolIds(), Avatars.IllustrationIds(), Avatars.FaceIds(), Avatars.EmojiIds() };
                const int d = 144, gap = 20;
                using (var sheet = new Bitmap(12 * (d + gap) + gap, rows.Length * (d + gap) + gap, PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(sheet))
                    {
                        g.Clear(Color.FromArgb(30, 30, 32));
                        for (int y = 0; y < rows.Length; y++)
                            for (int x = 0; x < rows[y].Length; x++)
                                using (var b = Avatars.Render(rows[y][x], d)) g.DrawImage(b, gap + x * (d + gap), gap + y * (d + gap), d, d);
                    }
                    sheet.Save(file, ImageFormat.Png);
                }
                return 0;
            }
            catch (Exception ex) { Program.Log(ex); return 1; }
        }
    }
}
