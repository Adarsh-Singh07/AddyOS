// The options the large widget views add: edit and delete events, delete reminders and notes, weather city search
// and units. Each one calls the code the Island and Settings already use.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;

namespace MacDock
{
    sealed partial class IslandSheet
    {
        public static void OpenEditor(LocalEvent e)
        {
            if (!IsOpen) return;
            var calendar = open.View as CalendarView;
            if (calendar != null) open.Show(new EventEditView(calendar, e));
        }
    }

    static partial class DeskArt
    {
        // Deleting is immediate; for five seconds a "Deleted. Undo" bar puts it back.
        static Action undo; static int undoAt;
        static bool CanUndo { get { return undo != null && unchecked(Environment.TickCount - undoAt) < 5000; } }

        public static void ForgetUndo() { undo = null; }

        static void Offer(Action back) { undo = back; undoAt = Environment.TickCount; }

        static void Toast(Graphics g, List<KeyValuePair<RectangleF, Action>> hits)
        {
            if (!CanUndo) return;
            var bar = new RectangleF(150, 462, 220, 38);
            Fill(g, Color.FromArgb(242, 58, 58, 62), bar, 19);
            T(g, "Deleted.", 13, false, Color.White, bar.X + 22, bar.Y, 100, bar.Height);
            var b = new RectangleF(bar.Right - 82, bar.Y + 5, 70, 28);
            T(g, "Undo", 13, true, Color.FromArgb(100, 180, 255), b.X, b.Y, b.Width, b.Height, StringAlignment.Center);
            Hit(hits, b, () => { Action back = undo; undo = null; if (back != null) back(); Program.Log("Widget delete undone"); });
        }

        // A small cross; "work" deletes.
        static void Cross(Graphics g, List<KeyValuePair<RectangleF, Action>> hits, float cx, float cy, Action work)
        {
            Dot(g, Faint, cx, cy, 10);
            using (var pen = new Pen(Dim, 1.6f) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round })
            {
                g.DrawLine(pen, cx - 3.5f, cy - 3.5f, cx + 3.5f, cy + 3.5f);
                g.DrawLine(pen, cx + 3.5f, cy - 3.5f, cx - 3.5f, cy + 3.5f);
            }
            Hit(hits, new RectangleF(cx - 12, cy - 12, 24, 24), () => { work(); Program.Log("Widget item deleted"); });
        }

        // Events added on this PC can be edited (the Island's editor) and deleted; subscribed ones are read only.
        static void EventActions(Graphics g, CalEvent e, float y, List<KeyValuePair<RectangleF, Action>> hits)
        {
            if (e.LocalId == null) return;
            LocalEvent own = LocalEvents.Find(e.LocalId);
            if (own == null) return;
            Hit(hits, new RectangleF(28, y, 420, 38), () => { Rectangle tile = DeskExpand.Area; After(() => IslandForm.EditEventFromDesk(own, tile)); });
            Cross(g, hits, 478, y + 18, () => { LocalEvents.Remove(own.Id); Offer(() => LocalEvents.Put(own)); });
        }

        static volatile List<string[]> cities;
        static volatile string cityNote;

        static void WeatherActions(Graphics g, List<KeyValuePair<RectangleF, Action>> hits)
        {
            List<string[]> found = cities;
            if (found != null)
            {
                for (int k = 0; k < Math.Min(3, found.Count); k++)
                {
                    string[] hit = found[k];
                    Pill(g, hits, new RectangleF(20 + k * 162, 484, 156, 28), hit[0] + ", " + hit[1], true, () => { SetCfg.Set("weather-place", hit[0] + "|" + hit[2] + "|" + hit[3], true); cities = null; cityNote = null; WeatherFeed.Poke(); }, 10.5f);
                }
            }
            else if (cityNote != null) T(g, cityNote, 12, false, Color.White, 28, 488, 464, 20, StringAlignment.Center);
            Pill(g, hits, new RectangleF(92, 520, 120, 30), "Search city", false, SearchCity, 12);
            Pill(g, hits, new RectangleF(220, 520, 90, 30), WeatherFeed.Fahrenheit ? "Use °C" : "Use °F", false, () => SetCfg.Set("weather-temp", WeatherFeed.Fahrenheit ? "c" : "f", true), 12);
            Pill(g, hits, new RectangleF(318, 520, 110, 30), "Refresh", false, () => WeatherFeed.Poke(), 12);
        }

        static void SearchCity()
        {
            DeskWindow from = DeskExpand.From;
            After(() =>
            {
                string name = RenameBox.Show("", "Search city");
                if (string.IsNullOrWhiteSpace(name)) return;
                cities = null;
                cityNote = WeatherFeed.NetOn ? "Searching..." : "Turn on internet features and Fetch weather first";
                if (from != null && !from.IsDisposed) DeskExpand.Open(from);
                if (!WeatherFeed.NetOn) return;
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try { var found = WeatherFeed.Search(name.Trim()); cityNote = found.Count == 0 ? "No city found" : null; cities = found.Count == 0 ? null : found; }
                    catch (Exception ex) { Program.Log(ex); cityNote = "Could not reach Open-Meteo"; }
                });
            });
        }

        static string CityState { get { return (cities == null ? 0 : cities.GetHashCode()) + cityNote; } }
    }
}
