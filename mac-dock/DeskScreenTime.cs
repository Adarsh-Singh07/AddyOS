// The Screen Time desktop widget, laid out as on iOS: total, hourly bars stacked by category, categories and the top
// apps with their own icons. All from what ScreenTime.cs counted on this PC.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace MacDock
{
    static partial class ScreenUse
    {
        public const int Social = 0, Work = 1, Creative = 2, Rest = 3;

        static readonly string[][] kinds =
        {
            new[] { "whatsapp", "telegram", "discord", "slack", "teams", "ms-teams", "instagram", "facebook", "messenger", "signal", "snapchat", "twitter", "reddit", "zoom", "skype", "phoneexperiencehost" },
            new[] { "winword", "excel", "powerpnt", "onenote", "onenoteim", "outlook", "olk", "code", "devenv", "cursor", "notepad", "notepad++", "claude", "chatgpt", "codex", "windowsterminal", "cmd", "powershell", "pwsh", "explorer", "files", "acrobat", "acrord32", "sumatrapdf", "notion", "obsidian", "calculatorapp", "tradingview", "idea64", "studio64" },
            new[] { "editcue", "photoshop", "illustrator", "adobe premiere pro", "afterfx", "lightroom", "obs64", "obs", "resolve", "blender", "figma", "canva", "mspaint", "paintstudio.view", "photos", "audacity", "capcut", "clipchamp", "snippingtool", "gimp-2.10", "inkscape", "krita" },
        };

        // Which of Apple's groups an app belongs to, by its program name; anything unknown is "other".
        public static int Category(string key)
        {
            string k = (key ?? "").ToLowerInvariant();
            for (int c = 0; c < kinds.Length; c++) if (Array.IndexOf(kinds[c], k) >= 0) return c;
            if (k.StartsWith("whatsapp")) return Social;
            if (k.StartsWith("editcue")) return Creative;
            return Rest;
        }

        // One day, "back" days before today. Stack: seconds per hour and category (hour * 4 + category).
        public static ScreenPeriod ReadDay(int back)
        {
            var r = new ScreenPeriod { Bars = new int[24], Stack = new int[96], Cats = new int[4], Apps = new List<ScreenApp>() };
            lock (gate)
            {
                Day d;
                if (!days.TryGetValue(Key(DateTime.Today.AddDays(-back)), out d)) return r;
                Array.Copy(d.Hours, r.Bars, 24);
                for (int h = 0; h < 24; h++)
                {
                    int known = 0;
                    for (int c = 0; c < 4; c++) { r.Stack[h * 4 + c] = d.Cats[h * 4 + c]; known += d.Cats[h * 4 + c]; }
                    r.Stack[h * 4 + Rest] += Math.Max(0, d.Hours[h] - known); // counted before hours were split by app
                }
                foreach (var kv in d.Apps)
                {
                    string name;
                    r.Apps.Add(new ScreenApp { Key = kv.Key, Seconds = kv.Value, Name = names.TryGetValue(kv.Key, out name) ? name : kv.Key });
                    r.Cats[Category(kv.Key)] += kv.Value; r.Total += kv.Value;
                }
                r.Apps = r.Apps.OrderByDescending(a => a.Seconds).ToList();
            }
            return r;
        }

        public static int Oldest { get { return KeepDays - 1; } }
    }

    static partial class DeskArt
    {
        public static int ScreenDay; // days back in the large view

        static readonly Color[] Kind = { Color.FromArgb(10, 132, 255), Color.FromArgb(64, 200, 190), Color.FromArgb(255, 159, 10), Color.FromArgb(142, 142, 147) };
        static readonly string[] KindName = { "Social", "Productivity & Finance", "Creativity" };

        static void Avatar(Graphics g, float x, float y, float d)
        {
            Avatars.Draw(g, new RectangleF(x, y, d, d));
        }

        // Hourly bars stacked by category, minute lines at 0 / 30 / 60 with their labels on the right.
        static void HourChart(Graphics g, ScreenPeriod p, RectangleF a, bool whole, float px)
        {
            int first = whole ? 0 : 7;
            for (int h = 0; h < first; h++) if (p.Bars[h] > 0) first = 0; // early use: show the whole day
            int count = 24 - first;
            float plot = a.Width - 26, w = plot / count, floor = a.Bottom - 15, tall = floor - a.Top - 5;
            using (var line = new Pen(Color.FromArgb(34, 255, 255, 255)))
            using (var dash = new Pen(Color.FromArgb(40, 255, 255, 255)) { DashStyle = DashStyle.Dash })
            {
                for (int m = 0; m <= 2; m++)
                {
                    float y = floor - tall * m / 2f;
                    g.DrawLine(line, a.X, y, a.X + plot, y);
                    T(g, m == 0 ? "0" : m * 30 + "m", px, false, Dim, a.X + plot + 3, y - 7, 26, 14);
                }
                for (int h = first; h < 24; h += 6)
                {
                    float x = a.X + (h - first) * w;
                    g.DrawLine(dash, x, a.Top, x, floor + 13);
                    T(g, (h % 12 == 0 ? 12 : h % 12) + (h < 12 ? " AM" : " PM"), px, false, Dim, x + 3, floor + 1, w * 6 - 3, 14);
                }
            }
            for (int h = first; h < 24; h++)
            {
                int all = 0; for (int c = 0; c < 4; c++) all += p.Stack[h * 4 + c];
                if (all <= 0) continue;
                float x = a.X + (h - first) * w + w * 0.18f, wide = w * 0.64f, high = Math.Max(2, tall * Math.Min(3600, all) / 3600f), y = floor;
                var state = g.Save();
                using (GraphicsPath bar = Layered.RoundedRect(new RectangleF(x, floor - high, wide, high + 3), Math.Min(2.5f, wide / 2)))
                {
                    g.SetClip(bar, CombineMode.Intersect);
                    g.SetClip(new RectangleF(x - 1, floor - high - 1, wide + 2, high + 1), CombineMode.Intersect);
                    for (int c = 0; c < 4; c++)
                    {
                        float part = high * p.Stack[h * 4 + c] / all;
                        if (part <= 0) continue;
                        y -= part;
                        using (var ink = new SolidBrush(Kind[c])) g.FillRectangle(ink, x, y, wide, part + 0.5f);
                    }
                }
                g.Restore(state);
            }
        }

        static void AppMark(Graphics g, ScreenApp a, float x, float y, float d)
        {
            Bitmap icon = ScreenUse.Icon(a.Key);
            if (icon != null) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(icon, x, y, d, d); }
            else { Fill(g, Color.FromArgb(40, 255, 255, 255), new RectangleF(x, y, d, d), d / 4); T(g, a.Name.Substring(0, 1), d * 0.5f, true, Ink, x, y, d, d, StringAlignment.Center); }
        }

        // Category totals, and the top six apps in three columns of two.
        static void KindsAndApps(Graphics g, ScreenPeriod p, float x, float y, float width, float gridTop, float rowHigh)
        {
            float[] share = { 0.24f, 0.48f, 0.28f };
            float at = x;
            for (int c = 0; c < 3; c++)
            {
                T(g, KindName[c], 11, true, Kind[c], at, y, width * share[c], 15);
                T(g, ScreenUse.Span(p.Cats[c]), 13, false, Ink, at, y + 15, width * share[c], 18);
                at += width * share[c];
            }
            for (int k = 0; k < Math.Min(6, p.Apps.Count); k++)
            {
                ScreenApp a = p.Apps[k];
                float cw = width / 3, cx = x + k % 3 * cw, cy = gridTop + k / 3 * rowHigh, d = Math.Min(28, rowHigh - 29);
                AppMark(g, a, cx + (cw - d) / 2, cy, d);
                T(g, a.Name, 10.5f, false, Ink, cx + 2, cy + d + 1, cw - 4, 14, StringAlignment.Center);
                T(g, ScreenUse.Span(a.Seconds), 10, false, Dim, cx + 2, cy + d + 14, cw - 4, 13, StringAlignment.Center);
            }
        }

        static void ScreenTimeTile(Graphics g, RectangleF r, int size)
        {
            ScreenPeriod p = ScreenUse.ReadDay(0);
            Avatar(g, 14, 13, 26);
            T(g, ScreenUse.Span(p.Total), size == 0 ? 21 : 24, true, Ink, 47, 10, size == 0 ? r.Width - 55 : 150, 32);
            if (!ScreenUse.Enabled) { T(g, "Counting is off", 12, false, Dim, 14, r.Height / 2, r.Width - 28, 18, StringAlignment.Center); return; }
            if (size == 0) { HourChart(g, p, new RectangleF(12, 52, r.Width - 20, r.Height - 60), false, 8.5f); return; }
            if (size == 1)
            {
                HourChart(g, p, new RectangleF(14, 52, 180, r.Height - 60), false, 9);
                float y = 13, row = (r.Height - 22) / 4;
                foreach (ScreenApp a in p.Apps.Take(4))
                {
                    AppMark(g, a, 206, y + (row - 24) / 2, 24);
                    T(g, a.Name, 11.5f, false, Ink, 236, y + row / 2 - 14, r.Width - 244, 15);
                    T(g, ScreenUse.Span(a.Seconds), 10.5f, false, Dim, 236, y + row / 2, r.Width - 244, 14);
                    y += row;
                }
                return;
            }
            HourChart(g, p, new RectangleF(16, 52, r.Width - 24, 124), true, 9.5f);
            KindsAndApps(g, p, 16, 186, r.Width - 32, 228, (r.Height - 232) / 2);
        }

        // The large view: the same layout, one day at a time.
        static void ScreenView(Graphics g, DeskItem i, List<KeyValuePair<RectangleF, Action>> hits)
        {
            ScreenDay = Math.Max(0, Math.Min(ScreenUse.Oldest, ScreenDay));
            ScreenPeriod p = ScreenUse.ReadDay(ScreenDay);
            DateTime day = DateTime.Today.AddDays(-ScreenDay);
            if (ScreenDay < ScreenUse.Oldest) Segment(g, hits, new RectangleF(412, 18, 36, 28), "‹", false, () => ScreenDay++, 15);
            if (ScreenDay > 0) Segment(g, hits, new RectangleF(456, 18, 36, 28), "›", false, () => ScreenDay--, 15);
            Avatar(g, 28, 62, 40);
            T(g, ScreenUse.Span(p.Total), 34, true, Ink, 78, 56, 240, 44);
            T(g, ScreenDay == 0 ? "Today" : ScreenDay == 1 ? "Yesterday" : day.ToString("dddd, d MMMM"), 13, false, Dim, 80, 100, 300, 18);
            HourChart(g, p, new RectangleF(28, 130, 468, 170), true, 11);
            if (p.Apps.Count == 0) { T(g, ScreenUse.Enabled ? "Nothing counted on this day" : "Counting is off in Settings", 14, false, Dim, 28, 380, 464, 22, StringAlignment.Center); return; }
            KindsAndApps(g, p, 28, 318, 464, 366, 70);
            float y = 510;
            if (p.Apps.Count > 6) T(g, "and " + (p.Apps.Count - 6) + " more apps", 12, false, Dim, 28, y, 464, 18, StringAlignment.Center);
        }
    }
}
