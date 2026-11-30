// Glue for the island's feature sections (Now Playing, Live Activities, Calendar, Weather): the compact pill, the
// panel sections, their Settings cards and their SF Symbols-style glyphs.
// Settings keys (dock.txt): island-media, island-activities, island-calendar, island-weather, island-weather-idle,
// island-city, island-worldclock, island-ics.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class IslandForm
    {
        enum Compact { None, Record, Timer, Pomo, Stopwatch, Meeting, Download, Copy, Media, Charging, Weather, Time, Live }

        static bool MediaCardOn { get { return SetCfg.GetBool("island-media", true); } }
        static bool ActivitiesOn { get { return SetCfg.GetBool("island-activities", true); } }
        static bool CalendarOn { get { return SetCfg.GetBool("island-calendar", true); } }
        static bool WeatherOn { get { return SetCfg.GetBool("island-weather", true); } }
        static bool WeatherIdleOn { get { return WeatherOn && SetCfg.GetBool("island-weather-idle", true); } }

        Compact compact = Compact.None;
        DateTime lastFeatureTick = DateTime.MinValue;

        // Once per Step: keeps the background sources running and picks what the compact pill shows.
        void TickFeatures()
        {
            DateTime now = DateTime.Now;
            if ((now - lastFeatureTick).TotalMilliseconds < 250) return;
            lastFeatureTick = now;
            TickActivities();
            TickExtraTimers();
            TickStrip();
            LoadClipPins();
            TickPinned();
            TickLenovo();
            if (CalendarOn) CalendarFeed.Ensure();
            if (WeatherIdleOn && Visible && !Fullscreen.Active) WeatherFeed.Ensure();
            compact = PickCompact();
            if (compact == Compact.None && !PrivacyActive && IdleShape == "time" && !(ShelfOn && shelf.Count > 0)) compact = Compact.Time;
            // When something starts playing, the stack turns to Now Playing.
            bool playing = MediaCardOn && Feed.Media != null && Feed.Media.Playing;
            if (playing && !wasPlaying && mode != Mode.Panel) { stackId = "media"; stackPos.Snap(0); }
            wasPlaying = playing;
        }
        bool wasPlaying;

        Compact PickCompact()
        {
            if (RecLive) return Compact.Record;
            if (PrivacyActive) return Compact.None; // the mic / camera dots keep the pill
            if (ActivitiesOn)
            {
                if (timerOn) return Compact.Timer;
                if (PomoActive) return Compact.Pomo;
                if (swOn) return Compact.Stopwatch;
            }
            if (CalendarOn && MeetingSoon) return Compact.Meeting;
            if (LiveShown) return Compact.Live;
            if (ActivitiesOn)
            {
                if (HubCfg.Downloads && ActivityFeed.Download != null) return Compact.Download;
                if (ActivityFeed.CopyPercent >= 0) return Compact.Copy;
            }
            if (MediaCardOn && Feed.Media != null && Feed.Media.Playing) return Compact.Media;
            if (ActivitiesOn && IslandCfg.PowerPopOn && SystemInfo.HasBattery && SystemInfo.Charging) return Compact.Charging;
            if (ShelfOn && shelf.Count > 0) return Compact.None;
            if (WeatherIdleOn && (!MediaCardOn || Feed.Media == null) && NetCfg.Weather && WeatherFeed.Current != null) return Compact.Weather;
            return Compact.None;
        }

        double CompactW { get { return compact == Compact.Media && PillLyrics != null ? 340 : compact == Compact.None ? IdleW : Math.Min(300, IdleH * (compact == Compact.Weather ? 3.4 : compact == Compact.Time ? 3.6 : compact == Compact.Media ? 4.6 : 5.2)); } }
        bool CompactShown { get { return mode == Mode.Idle && compact != Compact.None; } }

        // Leading glyph (or album art) and a trailing value, like the real island's compact activities.
        bool DrawCompact(Graphics g, RectangleF pill, int alpha)
        {
            if (compact == Compact.None) return false;
            float h = pill.Height, cy = pill.Top + h / 2f, lead = pill.Left + h / 2f + 2, gs = (h - 8) / 24f;
            var trail = new RectangleF(pill.Left + h + 2, pill.Top, pill.Width - h - 12, h + 1);
            var fmt = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter };
            string glyph = null, text = null;
            Color c = Color.White;
            switch (compact)
            {
                case Compact.Record: DrawRecPill(g, pill, alpha); return true;
                case Compact.Live:
                    glyph = "target"; c = Color.FromArgb(48, 209, 88);
                    text = Typography.Safe(LiveActivity.Detail.Length > 0 && LiveActivity.Detail.Length <= 12 ? LiveActivity.Detail : LiveActivity.Percent + "%"); break;
                case Compact.Time:
                    fmt.Alignment = StringAlignment.Center;
                    using (var tb = new SolidBrush(A(Color.White, alpha))) g.DrawString(DateTime.Now.ToString("h:mm"), nameFont, tb, new RectangleF(pill.Left, pill.Top, pill.Width, h + 1), fmt);
                    return true;
                case Compact.Media:
                    DrawArt(g, new RectangleF(pill.Left + 6, pill.Top + 3, h - 6, h - 6), (h - 6) / 4f, alpha);
                    var bars = new RectangleF(pill.Right - 10 - h * 0.8f, pill.Top + h * 0.22f, h * 0.8f, h * 0.56f);
                    DrawVisualizer(g, bars, alpha);
                    if (mode == Mode.Idle && alpha == 255) barsRect = bars;
                    Lyrics words = PillLyrics;
                    if (words != null) DrawPillLyric(g, RectangleF.FromLTRB(pill.Left + h + 8, pill.Top, pill.Right - 18 - h * 0.8f, pill.Bottom), words, alpha);
                    return true;
                case Compact.Timer: glyph = "timer"; c = Color.FromArgb(255, 159, 10); text = Clock(TimerRemain); break;
                case Compact.Pomo: glyph = pomo == PomoState.Focus ? "target" : "cup"; c = pomo == PomoState.Focus ? Color.FromArgb(255, 105, 97) : Color.FromArgb(48, 209, 88); text = Clock(PomoRemain); break;
                case Compact.Stopwatch: glyph = "stopwatch"; c = Color.FromArgb(255, 159, 10); text = Elapsed(SwElapsed); break;
                case Compact.Meeting:
                    CalEvent ev = CalendarFeed.Next;
                    if (ev == null) return false;
                    glyph = "calendar"; c = Color.FromArgb(255, 105, 97); text = ShortCountdown(ev); break;
                case Compact.Download:
                    DownloadInfo d = ActivityFeed.Download;
                    if (d == null) return false;
                    glyph = "download"; c = Color.FromArgb(10, 132, 255); text = Size(d.Bytes); break;
                case Compact.Copy: glyph = "copy"; c = Color.FromArgb(10, 132, 255); text = Math.Max(0, ActivityFeed.CopyPercent) + "%"; break;
                case Compact.Charging: glyph = "bolt"; c = Color.FromArgb(48, 209, 88); text = SystemInfo.BatteryPercent + "%"; break;
                case Compact.Weather:
                    Weather w = WeatherFeed.Current;
                    if (w == null) return false;
                    DrawWeatherIcon(g, w.Code, w.Day, lead, cy, gs, alpha);
                    text = w.Temp + "°"; break;
            }
            if (compact == Compact.Pomo && RingsOn) Ring(g, new RectangleF(pill.Left + 5, pill.Top + 4, h - 8, h - 8), PomoFraction, pomoPaused ? Color.Gray : c, 2.5f, alpha);
            else if (glyph != null) IslandGlyphs.Draw(g, glyph, lead, cy, gs, A(c, alpha));
            using (var b = new SolidBrush(A(c, alpha))) g.DrawString(text ?? "", nameFont, b, trail, fmt);
            return true;
        }

        // ---------- panel sections ----------

        int MediaSectionH { get { return MediaCardOn && Feed.Media != null ? MediaCardH : 0; } }
        int FeatureHeight()
        {
            if (IslandStack.On) return HubHomeHeight() + HomeHeight();
            return HomeHeight() + HubHomeHeight() + MediaSectionH + (ActivitiesOn ? ActivitiesHeight() : 0) + (CalendarOn ? CalendarHeight() : 0) + (WeatherOn ? WeatherHeight() : 0);
        }
        // Fewer notification rows while the sections are up, so the panel stays a comfortable height.
        List<NotificationInfo> FitRows(List<NotificationInfo> rows)
        {
            int taken;
            if (IslandStack.On)
            {
                EnsureCards();
                taken = HubHomeHeight() + (IslandStack.Shown().Count > 0 ? TallestCardH + DotsH + 4 : 0);
            }
            else
            {
                if (FeatureHeight() > MediaSectionH && rows.Count > 2) rows.RemoveRange(2, rows.Count - 2);
                taken = FeatureHeight();
            }
            int fit = Math.Max(0, (BodyH - taken - FooterH - 6) / (IslandStack.On ? RowSlot : RowH));
            if (rows.Count > fit) rows.RemoveRange(fit, rows.Count - fit);
            return rows;
        }

        static int TallestCardH { get { return (int)(164 * Ds); } } // the screenshot card with its preview

        // Every tab and card gets this much room, so the island keeps one size while you switch between them.
        int BodyH
        {
            get
            {
                int h = (int)(276 * Ds);
                if (AppsTabOn) h = Math.Max(h, AppsHeight() + 8);
                if (!IslandStack.On) h = Math.Max(h, FeatureHeight() + 2 * RowH + FooterH + 6); // sections listed one under another
                return h;
            }
        }

        void DrawFeatures(Graphics g, RectangleF pill, ref float y, Brush white, Brush gray, StringFormat left, int alpha)
        {
            y = DrawHubHome(g, pill, y, white, gray, alpha);
            if (IslandStack.On) { y += DrawHome(g, pill, y, white, gray, alpha); return; }
            if (MediaCardOn && Feed.Media != null)
            {
                DrawMediaCard(g, pill, y, white, gray, left, alpha);
                y += MediaSectionH;
            }
            if (ActivitiesOn) { DrawActivities(g, pill, y, white, gray, alpha); y += ActivitiesHeight(); }
            if (CalendarOn) { DrawCalendar(g, pill, y, white, gray, alpha); y += CalendarHeight(); }
            if (WeatherOn) { DrawWeather(g, pill, y, white, gray, alpha); y += WeatherHeight(); }
            y += DrawHome(g, pill, y, white, gray, alpha);
        }

        // A faint card behind a section.
        void DrawCard(Graphics g, RectangleF r, int alpha)
        {
            if (inTile && r.Height >= 60 * Ds) return; // the card is the tile itself; short rows stay as inner tiles
            using (var path = Continuous(r, 13))
            using (var b = new SolidBrush(A(Color.FromArgb(24, 255, 255, 255), alpha)))
                g.FillPath(b, path);
        }

        static string Size(long bytes)
        {
            if (bytes >= 1L << 30) return (bytes / (double)(1L << 30)).ToString("0.00") + " GB";
            if (bytes >= 1L << 20) return (bytes / (double)(1L << 20)).ToString("0.0") + " MB";
            return Math.Max(0, bytes / 1024) + " KB";
        }

        static string Elapsed(double secs)
        {
            var t = TimeSpan.FromSeconds(Math.Max(0, secs));
            return t.TotalHours >= 1 ? ((int)t.TotalHours) + ":" + t.Minutes.ToString("00") + ":" + t.Seconds.ToString("00") : t.Minutes + ":" + t.Seconds.ToString("00");
        }
    }

    // SF Symbols-style glyphs for the island sections, drawn like CcGlyphs: centred on (0,0) in a 24-unit box.
    static class IslandGlyphs
    {
        public static void Draw(Graphics g, string name, float cx, float cy, float scale, Color c)
        {
            GraphicsState state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TranslateTransform(cx, cy);
            g.ScaleTransform(scale, scale);
            using (var b = new SolidBrush(c))
            using (var p = new Pen(c, IslandTheme.GlyphStroke) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                Paint(g, name, b, p);
            g.Restore(state);
        }

        static void Tri(Graphics g, SolidBrush b, float x, float w, float h)
        {
            // the .fill triangles of SF Symbols: filled, with softened corners
            float soft = 2.4f, d = w > 0 ? 1 : -1;
            var corners = new[] { new PointF(x + d * soft / 2, -h + soft), new PointF(x + w - d * soft * 0.7f, 0), new PointF(x + d * soft / 2, h - soft) };
            g.FillPolygon(b, corners);
            using (var edge = new Pen(b.Color, soft) { LineJoin = LineJoin.Round }) g.DrawPolygon(edge, corners);
        }

        static void Soft(Graphics g, Brush b, float x, float y, float w, float h, float r)
        {
            using (var path = Layered.RoundedRect(new RectangleF(x, y, w, h), r)) g.FillPath(b, path);
        }

        static void Paint(Graphics g, string name, SolidBrush b, Pen p)
        {
            switch (name)
            {
                case "play": Tri(g, b, -6, 15, 9); break;
                case "pause": Soft(g, b, -7, -9, 5, 18, 1.8f); Soft(g, b, 2, -9, 5, 18, 1.8f); break;
                case "forward": Tri(g, b, -11, 11, 7); Tri(g, b, 0, 11, 7); break;
                case "backward": Tri(g, b, 11, -11, 7); Tri(g, b, 0, -11, 7); break;
                case "stop": Soft(g, b, -7, -7, 14, 14, 3); break;
                case "xmark": g.DrawLine(p, -6, -6, 6, 6); g.DrawLine(p, -6, 6, 6, -6); break;
                case "timer":
                    g.DrawEllipse(p, -9.5f, -9.5f, 19, 19); g.DrawLine(p, 0, 0, 0, -5.5f); g.DrawLine(p, 0, 0, 4, 2.5f); break;
                case "stopwatch":
                    g.DrawEllipse(p, -8.5f, -6.5f, 17, 17); g.DrawLine(p, -2.5f, -10.5f, 2.5f, -10.5f); g.DrawLine(p, 0, -10, 0, -7); g.DrawLine(p, 0, 2, 3.5f, -1.8f); break;
                case "target":
                    g.DrawEllipse(p, -9.5f, -9.5f, 19, 19); g.DrawEllipse(p, -4.5f, -4.5f, 9, 9); g.FillEllipse(b, -1.5f, -1.5f, 3, 3); break;
                case "cup":
                    g.DrawLines(p, new[] { new PointF(-8, -4), new PointF(-7, 6), new PointF(-4, 9), new PointF(2, 9), new PointF(5, 6), new PointF(6, -4), new PointF(-8, -4) });
                    g.DrawArc(p, 3, -2, 8, 7, -90, 180); g.DrawLine(p, -3, -10, -3, -8); g.DrawLine(p, 2, -10, 2, -8); break;
                case "download":
                    g.DrawEllipse(p, -10, -10, 20, 20); g.DrawLine(p, 0, -5, 0, 5); g.DrawLines(p, new[] { new PointF(-4, 1.5f), new PointF(0, 5.5f), new PointF(4, 1.5f) }); break;
                case "copy": // doc.on.doc
                    IslandTheme.DocOnDoc(g, 0, 0, b.Color); break;
                case "bolt":
                    g.FillPolygon(b, new[] { new PointF(2, -11), new PointF(-7, 2), new PointF(-0.5f, 2), new PointF(-2, 11), new PointF(7, -2), new PointF(0.5f, -2) }); break;
                case "calendar":
                    using (var path = Layered.RoundedRect(new RectangleF(-9.5f, -8.5f, 19, 18), 4)) g.DrawPath(p, path);
                    g.FillRectangle(b, -9.5f, -5, 19, 3); g.DrawLine(p, -5, -11, -5, -8); g.DrawLine(p, 5, -11, 5, -8);
                    for (int i = -1; i <= 1; i++) g.FillEllipse(b, i * 5 - 1.4f, 2.6f, 2.8f, 2.8f);
                    break;
                case "video":
                    using (var path = Layered.RoundedRect(new RectangleF(-11, -6.5f, 15, 13), 3)) g.FillPath(b, path);
                    g.FillPolygon(b, new[] { new PointF(5, -1.5f), new PointF(11, -6), new PointF(11, 6), new PointF(5, 1.5f) }); break;
            }
        }
    }
}
