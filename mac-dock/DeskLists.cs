// The Reminders and Notes widgets in the macOS style, tile and large view.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace MacDock
{
    static partial class DeskArt
    {
        // ---------- reminders ----------

        // list.bullet in a filled circle
        static void ListIcon(Graphics g, float cx, float cy, float rad)
        {
            Dot(g, Orange, cx, cy, rad);
            using (var pen = new Pen(Color.White, rad * 0.14f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                for (int k = -1; k <= 1; k++)
                {
                    float y = cy + k * rad * 0.36f;
                    Dot(g, Color.White, cx - rad * 0.44f, y, rad * 0.095f);
                    g.DrawLine(pen, cx - rad * 0.16f, y, cx + rad * 0.48f, y);
                }
        }

        static void ReminderRows(Graphics g, List<IslandNote> l, float x, float y, float width, int most, float row, float px, bool when, List<KeyValuePair<RectangleF, Action>> hits)
        {
            foreach (IslandNote item in l.Take(most))
            {
                IslandNote n = item;
                float d = px + 4;
                var c = new RectangleF(x, y + (px + 6 - d) / 2, d, d);
                using (var pen = new Pen(n.Done ? Orange : Color.FromArgb(120, Ink), 1.5f)) g.DrawEllipse(pen, c);
                if (n.Done) Dot(g, Orange, c.X + d / 2, c.Y + d / 2, d / 2 - 3.5f);
                Hit(hits, RectangleF.Inflate(c, 6, 5), () => { IslandNotes.Toggle(n); IslandForm.DeskRemindersChanged(); });
                T(g, n.Text, px, false, n.Done ? Dim : Ink, x + d + 8, y, width - d - 8, px + 6);
                if (when && n.When.Length > 0) T(g, n.When, px - 3, false, n.Overdue ? Red : Dim, x + d + 8, y + px + 6, width - d - 8, px + 2);
                using (var pen = new Pen(Faint)) g.DrawLine(pen, x + d + 8, y + row - 4, x + width, y + row - 4);
                y += row;
            }
        }

        static void Reminders(Graphics g, RectangleF r, int size, List<KeyValuePair<RectangleF, Action>> hits)
        {
            List<IslandNote> l = IslandNotes.Listed();
            string count = IslandNotes.Count.ToString();
            if (size == 1)
            {
                ListIcon(g, 32, 32, 16);
                T(g, count, 38, true, Ink, 14, 88, 90, 46);
                T(g, "Reminders", 14, true, Orange, 16, 132, 96, 20);
                if (l.Count == 0) T(g, "All done", 13, false, Dim, 120, 72, 210, 20, StringAlignment.Center);
                else ReminderRows(g, l, 118, 14, 210, 4, 36, 13, true, hits);
                return;
            }
            ListIcon(g, 31, 31, size == 0 ? 15 : 18);
            T(g, count, size == 0 ? 28 : 36, true, Ink, r.Width - 90, size == 0 ? 12 : 10, 76, size == 0 ? 36 : 46, StringAlignment.Far);
            float top = size == 0 ? 50 : 56;
            T(g, "Reminders", size == 0 ? 13 : 16, true, Orange, 16, top, r.Width - 32, 22);
            if (l.Count == 0) { T(g, "All done", 13, false, Dim, 16, r.Height / 2 + 14, r.Width - 32, 20, StringAlignment.Center); return; }
            if (size == 0) ReminderRows(g, l, 14, 76, r.Width - 26, 3, 27, 12.5f, false, hits);
            else ReminderRows(g, l, 18, 90, r.Width - 34, 6, 41, 14, true, hits);
        }

        static void RemindersView(Graphics g, List<KeyValuePair<RectangleF, Action>> hits)
        {
            List<IslandNote> l = IslandNotes.Listed();
            ListIcon(g, 488 - 18, 36, 18);
            T(g, IslandNotes.Count + " open", 14, true, Orange, 28, 50, 200, 20);
            if (l.Count == 0) T(g, "All done", 16, false, Dim, 28, 250, 464, 24, StringAlignment.Center);
            else
            {
                ReminderRows(g, l, 28, 86, 430, 9, 45, 15, true, hits);
                for (int k = 0; k < Math.Min(9, l.Count); k++) { IslandNote gone = l[k]; Cross(g, hits, 480, 98 + k * 45, () => { IslandNotes.Remove(gone); IslandForm.DeskRemindersChanged(); Offer(() => { IslandNotes.Add(gone); IslandForm.DeskRemindersChanged(); }); }); }
            }
            Pill(g, hits, new RectangleF(180, 508, 160, 34), "New reminder", true, () => After(() => { string t = RenameBox.Show("", "New reminder"); if (!string.IsNullOrWhiteSpace(t)) { IslandNotes.Add(t.Trim()); IslandForm.DeskRemindersChanged(); } }));
        }

        // ---------- notes ----------

        static List<NoteItem> Recent() { return QuickNotes.All.Where(n => (n.Text ?? "").Trim().Length > 0).OrderByDescending(n => n.Modified).ToList(); }

        static void Split(NoteItem n, out string title, out string preview)
        {
            string[] lines = n.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();
            title = lines.Length > 0 ? lines[0] : "New Note";
            preview = string.Join(" ", lines.Skip(1).ToArray());
            if (title.Length > 80) title = title.Substring(0, 80);
            if (preview.Length > 600) preview = preview.Substring(0, 600);
        }

        static string Edited(DateTime utc)
        {
            DateTime t = utc.ToLocalTime();
            return t.Date == DateTime.Today ? WeatherFeed.Clock(t) : t.Date == DateTime.Today.AddDays(-1) ? "Yesterday" : t.ToString("d/M/yy", Inv);
        }

        // folder
        static void Folder(Graphics g, float x, float y, float k, Color c)
        {
            using (var pen = new Pen(c, 1.3f * k) { LineJoin = LineJoin.Round })
                g.DrawPolygon(pen, new[] { new PointF(x, y + 1 * k), new PointF(x + 4 * k, y + 1 * k), new PointF(x + 5.5f * k, y + 2.8f * k), new PointF(x + 12 * k, y + 2.8f * k), new PointF(x + 12 * k, y + 9.5f * k), new PointF(x, y + 9.5f * k) });
        }

        static void NotesBand(Graphics g, RectangleF r, float high, float radius)
        {
            using (GraphicsPath p = Layered.RoundedRect(r, radius))
            {
                GraphicsState state = g.Save();
                g.SetClip(new RectangleF(0, 0, r.Width, high), CombineMode.Intersect);
                using (var b = new LinearGradientBrush(new RectangleF(0, -1, r.Width, high + 2), Color.FromArgb(255, 222, 66), Color.FromArgb(250, 190, 0), 90f)) g.FillPath(b, p);
                g.Restore(state);
            }
        }

        static void NoteRow(Graphics g, NoteItem n, float x, float y, float width, float px, int lines)
        {
            string title, preview;
            Split(n, out title, out preview);
            T(g, title, px, true, Ink, x, y, width, px + 6);
            string under = Edited(n.Modified) + "  " + (preview.Length == 0 ? "No additional text" : preview);
            if (lines < 2) T(g, under, px - 2, false, Dim, x, y + px + 6, width, px + 3);
            else Para(g, under, px - 1.5f, Dim, new RectangleF(x, y + px + 7, width, lines * (px + 3)));
        }

        static void Notes(Graphics g, RectangleF r, int size, List<KeyValuePair<RectangleF, Action>> hits)
        {
            List<NoteItem> l = Recent();
            NotesBand(g, r, 34, Radius);
            var dark = Color.FromArgb(60, 44, 0);
            Folder(g, 15, 12, 1.25f, dark);
            T(g, "Notes", 14, true, dark, 36, 7, r.Width - 50, 22);
            if (l.Count == 0) T(g, "No notes yet", 13, false, Dim, 16, 48, r.Width - 32, 20);
            else if (size == 0) NoteRow(g, l[0], 14, 42, r.Width - 26, 13.5f, 4);
            else
            {
                float y = 42, row = size == 1 ? 40 : 50;
                foreach (NoteItem n in l.Take(size == 1 ? 3 : 5))
                {
                    NoteRow(g, n, 18, y, r.Width - 34, size == 1 ? 13 : 14.5f, 1);
                    if (size == 2) { using (var pen = new Pen(Faint)) g.DrawLine(pen, 18, y + row - 5, r.Width - 16, y + row - 5); }
                    y += row;
                }
                if (size == 2) { Folder(g, 18, r.Height - 24, 1.1f, Dim); T(g, "Notes  ·  " + l.Count, 11.5f, false, Dim, 38, r.Height - 28, 200, 18); }
            }
            if (!DeskExpand.Enabled) Hit(hits, r, () => IslandForm.OpenQuickNoteFromTile());
        }

        static void NotesView(Graphics g, List<KeyValuePair<RectangleF, Action>> hits)
        {
            List<NoteItem> l = Recent();
            NotesBand(g, new RectangleF(0, 0, 520, 560), 56, PanelRadius);
            T(g, "Notes", 20, true, Color.FromArgb(60, 44, 0), 28, 14, 360, 28);
            if (l.Count == 0) T(g, "No notes yet", 16, false, Dim, 28, 250, 464, 24, StringAlignment.Center);
            float y = 70;
            foreach (NoteItem item in l.Take(5))
            {
                NoteItem n = item;
                var row = new RectangleF(24, y, 472, 78);
                Fill(g, Faint, row, 14);
                NoteRow(g, n, 40, y + 8, 400, 15, 1);
                Folder(g, 40, y + 59, 1.1f, Dim); T(g, "Notes", 11.5f, false, Dim, 60, y + 55, 120, 18);
                Hit(hits, row, () => { Rectangle tile = DeskExpand.Area; After(() => IslandForm.NoteFromDesk(n, tile)); });
                Cross(g, hits, 474, y + 24, () => { QuickNotes.Remove(n); Offer(() => QuickNotes.Restore(n)); });
                y += 85;
            }
            Pill(g, hits, new RectangleF(190, 508, 140, 34), "New note", true, () => { Rectangle tile = DeskExpand.Area; After(() => IslandForm.NoteFromDesk(null, tile)); });
        }
    }
}
