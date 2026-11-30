// The Batteries widget, after the iOS / macOS one: ring gauges with the device's picture inside, a bolt while charging,
// and the level underneath. This PC first, then the Bluetooth devices Windows reports a level for.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace MacDock
{
    static partial class DeskArt
    {
        sealed class Cell1 { public string Name, Kind, Note; public int Level; public bool Charging; }

        static List<Cell1> Cells()
        {
            var l = new List<Cell1>();
            if (SystemInfo.HasBattery) l.Add(new Cell1 { Name = "This PC", Kind = "laptop", Level = SystemInfo.BatteryPercent, Charging = SystemInfo.OnAc, Note = SystemInfo.Charging ? "Charging" : SystemInfo.OnAc ? "Plugged in" : "On battery" });
            foreach (DeviceBattery d in BatteryWatch.Devices) l.Add(new Cell1 { Name = d.Name, Kind = KindOf(d.Name), Level = d.Percent, Note = "Bluetooth" });
            return l;
        }

        static string KindOf(string name)
        {
            string n = (name ?? "").ToLowerInvariant();
            Func<string[], bool> has = words => Array.Exists(words, w => n.Contains(w));
            if (n.Contains("case")) return "case";
            if (has(new[] { "mouse", "mx master", "mx anywhere", "trackpad" })) return "mouse";
            if (has(new[] { "keyboard", "keys" })) return "keyboard";
            if (has(new[] { "airpods max", "headphone", "headset", "wh-", "over-ear" })) return "headphones";
            if (has(new[] { "airpod", "buds", "pods", "earbud", "wf-", "tws" })) return "earbuds";
            if (has(new[] { "phone", "galaxy s", "galaxy a", "pixel", "redmi", "oneplus" })) return "phone";
            if (has(new[] { "speaker", "soundbar", "boom", "jbl" })) return "speaker";
            if (has(new[] { "controller", "gamepad", "xbox", "dualsense" })) return "gamepad";
            return "other";
        }

        // Pictures drawn on a 40 x 40 grid centred on (0, 0).
        static void Device(Graphics g, string kind, float cx, float cy, float k, Color c)
        {
            GraphicsState state = g.Save();
            g.TranslateTransform(cx, cy); g.ScaleTransform(k, k);
            Color hole = Color.FromArgb(28, 28, 30);
            using (var b = new SolidBrush(c))
            using (var cut = new SolidBrush(hole))
            using (var p = new Pen(c, 2.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                Action<float, float, float, float, float> box = (x, y, w, h, r) => Fill(g, c, new RectangleF(x, y, w, h), r);
                Action<float, float, float, float, float> line = (x, y, w, h, r) => { using (GraphicsPath path = Layered.RoundedRect(new RectangleF(x, y, w, h), r)) g.DrawPath(p, path); };
                switch (kind)
                {
                    case "laptop":
                        line(-13.5f, -12, 27, 19, 3);
                        box(-19, 9.5f, 38, 3.6f, 1.8f);
                        break;
                    case "phone":
                        line(-9, -17, 18, 34, 4.5f);
                        box(-3.5f, -14, 7, 2.6f, 1.3f);
                        box(-4, 11, 8, 1.8f, 0.9f);
                        break;
                    case "earbuds":
                        foreach (int side in new[] { -1, 1 })
                        {
                            g.FillEllipse(b, side * 10 - 7.5f, -14, 15, 15);
                            box(side * 8 - 2.4f, -6, 4.8f, 21, 2.4f);
                            g.FillEllipse(cut, side * 15 - 3, -8.5f, 6, 6);
                        }
                        break;
                    case "case":
                        box(-17, -13, 34, 27, 9);
                        g.FillRectangle(cut, -17, -4.6f, 34, 1.6f);
                        g.FillRectangle(b, -7, -5.6f, 14, 3.6f); g.FillRectangle(cut, -6, -5.2f, 12, 2.4f);
                        g.FillEllipse(cut, -1.8f, 2, 3.6f, 3.6f);
                        break;
                    case "headphones":
                        g.DrawArc(p, -14, -15, 28, 28, 180, 180);
                        box(-16.5f, -2, 8, 16, 3.5f); box(8.5f, -2, 8, 16, 3.5f);
                        break;
                    case "mouse":
                        line(-10, -16, 20, 32, 10);
                        g.DrawLine(p, 0, -11, 0, -4);
                        break;
                    case "keyboard":
                        line(-18, -10, 36, 20, 4);
                        for (int row = 0; row < 2; row++) for (int key = 0; key < 6; key++) g.FillEllipse(b, -14 + key * 5.2f, -6 + row * 5, 2.4f, 2.4f);
                        box(-8, 4, 16, 2.4f, 1.2f);
                        break;
                    case "speaker":
                        line(-11, -17, 22, 34, 5);
                        g.FillEllipse(b, -3.5f, -12, 7, 7); g.DrawEllipse(p, -6, -1, 12, 12);
                        break;
                    case "gamepad":
                        box(-18, -9, 36, 20, 9);
                        g.FillRectangle(cut, -12, -0.5f, 9, 3); g.FillRectangle(cut, -9, -3.5f, 3, 9);
                        g.FillEllipse(cut, 5, -3, 4, 4); g.FillEllipse(cut, 10, 2, 4, 4);
                        break;
                    default: // the Bluetooth rune
                        g.DrawLines(p, new[] { new PointF(-8, -7), new PointF(8, 8), new PointF(0, 15), new PointF(0, -15), new PointF(8, -8), new PointF(-8, 7) });
                        break;
                }
            }
            g.Restore(state);
        }

        // An empty slot (null) is a plain grey ring.
        static void Gauge(Graphics g, Cell1 c, float cx, float cy, float rad)
        {
            float wide = rad * 0.165f;
            Color track = Color.FromArgb(44, 255, 255, 255);
            using (var pen = new Pen(track, wide)) g.DrawEllipse(pen, cx - rad, cy - rad, rad * 2, rad * 2);
            if (c == null) return;
            Color level = c.Level <= 20 && !c.Charging ? Red : Color.FromArgb(101, 206, 103);
            if (c.Level > 0)
                using (var pen = new Pen(level, wide) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawArc(pen, cx - rad, cy - rad, rad * 2, rad * 2, -90, Math.Min(100, c.Level) * 3.6f);
            Device(g, c.Kind, cx, cy, rad / 33, Ink);
            if (!c.Charging) return;
            float k = rad / 44, top = cy - rad;
            var bolt = new[] { new PointF(cx + 2.5f * k, top - 13 * k), new PointF(cx - 8 * k, top + 2 * k), new PointF(cx - 1 * k, top + 2 * k), new PointF(cx - 3.5f * k, top + 13 * k), new PointF(cx + 8 * k, top - 2.5f * k), new PointF(cx + 1 * k, top - 2.5f * k) };
            Color back = Color.FromArgb(28, 28, 30);
            using (var edge = new Pen(back, 5 * k) { LineJoin = LineJoin.Round }) g.DrawPolygon(edge, bolt);
            using (var b = new SolidBrush(level)) g.FillPolygon(b, bolt);
        }

        static void Battery(Graphics g, RectangleF r, int size)
        {
            List<Cell1> l = Cells();
            if (size == 0)
            {
                for (int k = 0; k < 4; k++)
                {
                    float cx = 46 + (k % 2) * 72, cy = 46 + (k / 2) * 72;
                    Gauge(g, k < l.Count ? l[k] : null, cx, cy, 28);
                }
                return;
            }
            if (size == 1)
            {
                for (int k = 0; k < 4; k++)
                {
                    float cx = 50 + k * 81.4f;
                    Gauge(g, k < l.Count ? l[k] : null, cx, 70, 31);
                    if (k < l.Count) T(g, l[k].Level + "%", 20, false, Ink, cx - 40, 114, 80, 28, StringAlignment.Center);
                }
                return;
            }
            for (int k = 0; k < 4; k++)
            {
                float cx = 92 + (k % 2) * 160, cy = 82 + (k / 2) * 160;
                Gauge(g, k < l.Count ? l[k] : null, cx, cy, 48);
                if (k < l.Count) T(g, l[k].Level + "%", 24, false, Ink, cx - 60, cy + 57, 120, 30, StringAlignment.Center);
            }
        }

        // The macOS Batteries widget, large: one row a device (this PC first) with its ring, name, state and level.
        static void BatteryView(Graphics g)
        {
            List<Cell1> l = Cells();
            if (l.Count == 0) { T(g, "No batteries", 16, true, Dim, 28, 260, 464, 24, StringAlignment.Center); return; }
            for (int k = 0; k < Math.Min(5, l.Count); k++)
            {
                float y = 62 + k * 96;
                Gauge(g, l[k], 70, y + 46, 34);
                T(g, l[k].Name, 18, true, Ink, 126, y + 22, 250, 26);
                T(g, l[k].Note, 13, false, Dim, 126, y + 50, 250, 20);
                T(g, l[k].Level + "%", 32, false, Ink, 360, y + 24, 132, 44, StringAlignment.Far);
                if (k + 1 < Math.Min(5, l.Count)) using (var pen = new Pen(Faint)) g.DrawLine(pen, 126, y + 94, 492, y + 94);
            }
        }
    }
}
