// The expanded Quick Note, after macOS Notes: a searchable list with a pinned section, and an editor whose first line
// is a large title. The two pages slide on a spring paced by the display.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace MacDock
{
    // SF Symbols style line glyphs, centred on (x, y), about 16 units across.
    static class NoteGlyphs
    {
        public static void Draw(Graphics g, string name, float x, float y, float s, Color c, bool fill = false)
        {
            GraphicsState state = g.Save();
            g.TranslateTransform(x, y); g.ScaleTransform(s, s);
            using (var p = new Pen(c, 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (var b = new SolidBrush(c))
                switch (name)
                {
                    case "compose": // square.and.pencil
                        using (var path = new GraphicsPath())
                        {
                            path.AddLine(0, -5.5f, -4, -5.5f); path.AddArc(-7, -5.5f, 5, 5, 270, -90);
                            path.AddArc(-7, 2, 5, 5, 180, -90); path.AddArc(0.5f, 2, 5, 5, 90, -90); path.AddLine(5.5f, 4, 5.5f, 0.5f);
                            g.DrawPath(p, path);
                        }
                        g.DrawPolygon(p, new[] { new PointF(5.2f, -7.4f), new PointF(7.4f, -5.2f), new PointF(0.4f, 1.8f), new PointF(-2.4f, 2.4f), new PointF(-1.8f, -0.4f) });
                        break;
                    case "trash":
                        g.DrawLine(p, -6.5f, -4.5f, 6.5f, -4.5f);
                        g.DrawLines(p, new[] { new PointF(-2.5f, -4.8f), new PointF(-2, -7), new PointF(2, -7), new PointF(2.5f, -4.8f) });
                        g.DrawLines(p, new[] { new PointF(-5, -4.5f), new PointF(-4, 7), new PointF(4, 7), new PointF(5, -4.5f) });
                        g.DrawLine(p, -1.8f, -1.5f, -1.5f, 4); g.DrawLine(p, 1.8f, -1.5f, 1.5f, 4);
                        break;
                    case "pin":
                        g.RotateTransform(40);
                        var head = new[] { new PointF(-3, -7), new PointF(3, -7), new PointF(2.4f, -2), new PointF(4.8f, 1.5f), new PointF(-4.8f, 1.5f), new PointF(-2.4f, -2) };
                        if (fill) g.FillPolygon(b, head);
                        g.DrawPolygon(p, head); g.DrawLine(p, 0, 1.5f, 0, 7.5f);
                        break;
                }
            g.Restore(state);
        }
    }

    sealed partial class IslandForm
    {
        internal sealed class QuickNoteView : SheetView
        {
            const int Limit = 20000;
            static readonly Font TitleFace = Typography.Display(17f, Weight.Semibold);
            static readonly Font BodyFace = Typography.Text(10.5f, Weight.Regular);

            struct Line { public int From; public float Y, H; public Font Face; }

            readonly LineInput search = new LineInput(60);
            readonly Stopwatch clock = Stopwatch.StartNew();
            Spring slide = new Spring(0);       // 0 = list, 1 = editor
            double slideAt;
            bool editing;
            string id;                          // the note in the editor
            float listScroll;
            bool restoreList;
            int caret;
            bool keepCaret, copied;
            NoteItem deleted;                   // what the last delete removed, for Undo
            List<Line> lines = new List<Line>();
            string wrapped; float wrappedWidth;
            readonly Dictionary<long, float> widths = new Dictionary<long, float>();

            public override string Title { get { return "Notes"; } }
            public override string Symbol { get { return "note"; } }
            public override Color Tint { get { return SysYellow; } }
            public override int RefreshMs { get { return 530; } }
            public override bool HasPlus { get { return true; } }
            public override string PlusGlyph { get { return "compose"; } }
            public override bool Animating { get { return !slide.IsSettled(editing ? 1 : 0); } }
            public override void Act() { NewNote(); }
            public override void Back() { if (editing) ShowList(); else base.Back(); }
            public override void Closed() { Prune(); }

            static string Plain(string t) { return t.Replace("\r\n", "\n").Replace('\r', '\n'); }
            NoteItem Note { get { return id == null ? null : QuickNotes.Find(id); } }
            string Body { get { NoteItem n = Note; return n == null ? "" : Plain(n.Text); } }

            // ---------- moving between the pages ----------

            void Go(bool toEditor)
            {
                if (editing == toEditor) return;
                if (toEditor) listScroll = S.Scroll; else restoreList = true;
                editing = toEditor; slideAt = clock.Elapsed.TotalSeconds;
                S.ScrollTop();
            }

            // From a desktop widget: straight into the editor, with a new note when none is given.
            public void Compose(NoteItem n) { Open(n ?? QuickNotes.Create()); }

            void Open(NoteItem n)
            {
                QuickNotes.Select(n);
                Go(true);
                id = n.Id; caret = Body.Length; keepCaret = false; copied = false; deleted = null;
                S.ScrollTop();
                S.Changed();
            }

            void NewNote()
            {
                NoteItem n = editing ? Note : null;
                if (n != null && n.Text.Trim().Length == 0) return; // already on an empty one
                search.Clear();
                Open(QuickNotes.Create());
            }

            // A note left empty is not kept.
            void Prune()
            {
                NoteItem n = Note;
                if (editing && n != null && n.Text.Trim().Length == 0) QuickNotes.Remove(n);
            }

            void ShowList() { Prune(); Go(false); S.Changed(); }

            void Delete(NoteItem n)
            {
                if (n == null) return;
                QuickNotes.Remove(n);
                deleted = n.Text.Trim().Length == 0 ? null : n;
                Go(false); S.Changed();
            }

            void Pin(NoteItem n) { if (n != null) { QuickNotes.TogglePin(n.Id); S.Changed(); } }

            // ---------- editing ----------

            void Set(string text, int at)
            {
                NoteItem n = Note;
                if (n == null) return;
                QuickNotes.Write(n, text.Replace("\n", "\r\n"));
                caret = at; copied = false; keepCaret = true;
                S.Changed();
            }

            void Insert(string add)
            {
                string t = Body;
                int at = Math.Min(caret, t.Length);
                if (t.Length + add.Length > Limit) add = add.Substring(0, Math.Max(0, Math.Min(add.Length, Limit - t.Length)));
                if (add.Length > 0) Set(t.Insert(at, add), at + add.Length);
            }

            void Copy()
            {
                try { NoteItem n = Note; if (n != null && n.Text.Length > 0) { Clipboard.SetText(n.Text); copied = true; } }
                catch (Exception e) { Program.Log("Quick note copy: " + e.Message); }
                S.Changed();
            }

            public override void Typed(char c)
            {
                if (editing) Insert(c.ToString());
                else { search.Type(c); S.ScrollTop(); S.Changed(); }
            }

            public override bool Key(Keys key)
            {
                if (key == (Keys.Control | Keys.N)) { NewNote(); return true; }
                if (!editing)
                {
                    if (key == Keys.Escape && search.Text.Length > 0) search.Clear();
                    else if (key == Keys.Return) { var found = Matches(); if (found.Count > 0) Open(found[0]); return true; }
                    else if (!search.Key(key)) return false;
                    S.ScrollTop(); S.Changed(); return true;
                }
                if (key == Keys.Escape) { ShowList(); return true; }
                string t = Body;
                int at = Math.Min(caret, t.Length);
                int prev = at - (at > 1 && char.IsLowSurrogate(t[at - 1]) ? 2 : at > 0 ? 1 : 0);
                int next = at + (at < t.Length - 1 && char.IsHighSurrogate(t[at]) ? 2 : at < t.Length ? 1 : 0);
                int line = LineOf(at);
                switch (key)
                {
                    case Keys.Return: Insert("\n"); return true;
                    case Keys.Back: if (at > 0) Set(t.Remove(prev, at - prev), prev); return true;
                    case Keys.Delete: if (at < t.Length) Set(t.Remove(at, next - at), at); return true;
                    case Keys.Left: caret = prev; break;
                    case Keys.Right: caret = next; break;
                    case Keys.Home: caret = at == 0 ? 0 : t.LastIndexOf('\n', at - 1) + 1; break;
                    case Keys.End: { int n = t.IndexOf('\n', at); caret = n < 0 ? t.Length : n; break; }
                    case Keys.Up:
                    case Keys.Down:
                        int to = line + (key == Keys.Up ? -1 : 1);
                        if (to >= 0 && to < lines.Count)
                        {
                            int end = to + 1 < lines.Count ? lines[to + 1].From - 1 : t.Length;
                            caret = Math.Max(0, Math.Min(t.Length, Math.Max(lines[to].From, Math.Min(end, lines[to].From + at - lines[line].From))));
                        }
                        break;
                    case Keys.Control | Keys.C: Copy(); return true;
                    case Keys.Control | Keys.V:
                        try { if (Clipboard.ContainsText()) Insert(Plain(Clipboard.GetText()).Replace('\t', ' ')); }
                        catch (Exception e) { Program.Log("Quick note paste: " + e.Message); }
                        return true;
                    default: return false;
                }
                keepCaret = true; S.Changed();
                return true;
            }

            int LineOf(int at)
            {
                int line = lines.Count - 1;
                while (line > 0 && lines[line].From > at) line--;
                return Math.Max(0, line);
            }

            // ---------- drawing ----------

            public override void Draw(Graphics g, RectangleF p, int a)
            {
                OpenForShot();
                double now = clock.Elapsed.TotalSeconds, target = editing ? 1 : 0;
                if (!slide.IsSettled(target)) slide.Step(target, 22, 1.0, Math.Max(0, Math.Min(0.05, now - slideAt)));
                if (slide.IsSettled(target)) slide.Snap(target);
                slideAt = now;
                float t = (float)Math.Max(0, Math.Min(1, slide.Value));
                GraphicsState state = g.Save();
                g.SetClip(p, CombineMode.Intersect);
                if (t < 1) ListPage(g, new RectangleF(p.Left - t * p.Width * 0.35f, p.Top, p.Width, p.Height), (int)(a * (1 - t)));
                if (t > 0) EditorPage(g, new RectangleF(p.Left + (1 - t) * p.Width, p.Top, p.Width, p.Height), (int)(a * t));
                g.Restore(state);
            }

            List<NoteItem> Matches()
            {
                string q = search.Text.Trim();
                var found = QuickNotes.All.FindAll(n => q.Length == 0 || n.Text.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0);
                found.Sort((i, j) => i.Pinned != j.Pinned ? (i.Pinned ? -1 : 1) : j.Modified.CompareTo(i.Modified));
                return found;
            }

            static string When(DateTime utc)
            {
                DateTime d = utc.ToLocalTime();
                int days = (DateTime.Today - d.Date).Days;
                return days <= 0 ? d.ToString("t") : days == 1 ? "Yesterday" : days < 7 ? d.ToString("dddd") : d.ToString("d");
            }

            void RoundButton(Graphics g, RectangleF r, string glyph, Color color, int a, bool fill, Action click)
            {
                bool hot = r.Contains(S.Pointer);
                S.Round(g, r, r.Height / 2, IslandSheet.A(Color.FromArgb(hot ? 62 : 30, 255, 255, 255), a));
                NoteGlyphs.Draw(g, glyph, r.Left + r.Width / 2, r.Top + r.Height / 2, r.Height / 26f, IslandSheet.A(color, a), fill);
                S.AddHit(Rectangle.Round(r), click);
            }

            void ListPage(Graphics g, RectangleF p, int a)
            {
                float s = S.Ds, left = p.Left + 18, w = p.Width - 36, y = p.Top + 4 * s;
                var field = new RectangleF(left, y, w, 32 * s);
                S.Round(g, field, 10 * s, S.Fill(a));
                StackSymbols.Draw(g, "search", field.Left + 16 * s, field.Top + field.Height / 2, 0.55f * s, S.Gray(a));
                search.Draw(g, new RectangleF(field.Left + 30 * s, field.Top, field.Width - 40 * s, field.Height), S.Row, S.White(a), IslandSheet.A(SysYellow, a), S.Faint(a), "Search", !editing);
                S.AddHit(Rectangle.Round(field), () => { search.Click(S.Pointer.X); S.Changed(); });
                y += 40 * s;

                List<NoteItem> found = Matches();
                var area = new RectangleF(p.Left, y, p.Width, p.Bottom - 34 * s - y);
                float off = editing ? listScroll : restoreList ? listScroll : S.Scroll, at = y - off, total = 0;
                bool anyPinned = found.Count > 0 && found[0].Pinned;
                GraphicsState state = g.Save();
                g.SetClip(area, CombineMode.Intersect);
                NoteItem current = QuickNotes.Current;
                for (int i = 0; i < found.Count; i++)
                {
                    NoteItem n = found[i];
                    bool first = i == 0 || found[i - 1].Pinned != n.Pinned;
                    if (first && anyPinned)
                    {
                        S.Say(g, n.Pinned ? "Pinned" : "Notes", S.Row, S.White(a), new RectangleF(left + 4, at, w, 24 * s));
                        at += 26 * s; total += 26 * s;
                    }
                    var r = new RectangleF(left, at, w, 50 * s);
                    at += 53 * s; total += 53 * s;
                    if (r.Bottom < area.Top || r.Top > area.Bottom) continue;
                    var visible = RectangleF.Intersect(r, area);
                    bool hot = visible.Contains(S.Pointer);
                    bool on = current != null && current.Id == n.Id;
                    S.Round(g, r, 12 * s, on ? IslandSheet.A(Color.FromArgb(hot ? 92 : 70, SysYellow), a) : hot ? IslandSheet.A(Color.FromArgb(46, 255, 255, 255), a) : S.Fill(a));
                    string title = null, preview = null;
                    foreach (string raw in Plain(n.Text.Length > 600 ? n.Text.Substring(0, 600) : n.Text).Split('\n'))
                    {
                        string line = raw.Trim();
                        if (line.Length == 0) continue;
                        if (title == null) title = line; else { preview = line; break; }
                    }
                    float textW = r.Width - 24 * s - (hot ? 66 * s : 0);
                    S.Say(g, title ?? "New Note", S.Row, S.White(a), new RectangleF(r.Left + 12 * s, r.Top + 5 * s, textW, 20 * s));
                    string when = When(n.Modified);
                    float dw = g.MeasureString(when, S.Caption).Width + 6 * s;
                    S.Say(g, when, S.Caption, IslandSheet.A(Color.FromArgb(215, 255, 255, 255), a), new RectangleF(r.Left + 12 * s, r.Top + 26 * s, dw, 18 * s));
                    S.Say(g, preview ?? "No additional text", S.Caption, S.Gray(a), new RectangleF(r.Left + 18 * s + dw, r.Top + 26 * s, textW - dw - 6 * s, 18 * s));
                    NoteItem note = n;
                    S.AddHit(Rectangle.Round(visible), () => Open(note));
                    if (hot)
                    {
                        float by = r.Top + 12 * s, bs = 26 * s;
                        RoundButton(g, new RectangleF(r.Right - 10 * s - bs, by, bs, bs), "trash", SysRed, a, false, () => Delete(note));
                        RoundButton(g, new RectangleF(r.Right - 16 * s - 2 * bs, by, bs, bs), "pin", SysYellow, a, note.Pinned, () => Pin(note));
                    }
                }
                g.Restore(state);
                if (found.Count == 0) S.Say(g, search.Text.Length > 0 ? "No results" : "No notes", S.Caption, S.Faint(a), new RectangleF(left, y + 30 * s, w, 24 * s), StringAlignment.Center);
                if (!editing)
                {
                    S.ScrollLimit(total - area.Height);
                    if (restoreList) { restoreList = false; S.ScrollTo(listScroll); }
                }

                var foot = new RectangleF(left, p.Bottom - 32 * s, w, 24 * s);
                if (deleted != null)
                {
                    S.Say(g, "Note deleted", S.Caption, S.Gray(a), new RectangleF(left + 4, foot.Top, w - 90 * s, foot.Height));
                    NoteItem back = deleted;
                    S.Button(g, new RectangleF(foot.Right - 76 * s, foot.Top, 76 * s, foot.Height), "Undo", SysYellow, a, () => { QuickNotes.Restore(back); deleted = null; S.Changed(); });
                }
                else S.Say(g, found.Count + (found.Count == 1 ? " Note" : " Notes"), S.Caption, S.Faint(a), foot, StringAlignment.Center);
            }

            void EditorPage(Graphics g, RectangleF p, int a)
            {
                float s = S.Ds, left = p.Left + 18, w = p.Width - 36, y = p.Top + 2 * s;
                NoteItem n = Note;
                if (n != null) S.Say(g, n.Modified.ToLocalTime().ToString("d MMMM yyyy 'at' ", CultureInfo.CurrentCulture) + n.Modified.ToLocalTime().ToString("t"), S.Caption, S.Faint(a), new RectangleF(left, y, w, 18 * s), StringAlignment.Center);
                y += 22 * s;
                var box = new RectangleF(left, y, w, p.Bottom - 52 * s - y);
                S.Round(g, box, 14 * s, S.Fill(a));
                var inner = RectangleF.Inflate(box, -14 * s, -10 * s);
                string text = Body;
                int at = Math.Max(0, Math.Min(caret, text.Length));
                using (var sf = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoClip, LineAlignment = StringAlignment.Center })
                using (var white = new SolidBrush(S.White(a)))
                {
                    if (wrapped != text || wrappedWidth != inner.Width) { lines = Wrap(g, sf, text, inner.Width - 4, s); wrapped = text; wrappedWidth = inner.Width; }
                    int line = LineOf(at);
                    float total = lines[lines.Count - 1].Y + lines[lines.Count - 1].H;
                    if (editing)
                    {
                        S.ScrollLimit(total - inner.Height);
                        if (keepCaret)
                        {
                            keepCaret = false;
                            if (lines[line].Y < S.Scroll) S.ScrollTo(lines[line].Y);
                            else if (lines[line].Y + lines[line].H > S.Scroll + inner.Height) S.ScrollTo(lines[line].Y + lines[line].H - inner.Height);
                        }
                    }
                    float off = editing ? S.Scroll : 0;
                    GraphicsState state = g.Save();
                    g.SetClip(inner, CombineMode.Intersect);
                    for (int i = 0; i < lines.Count; i++)
                    {
                        Line l = lines[i];
                        float ly = inner.Top + l.Y - off;
                        if (ly + l.H < inner.Top || ly > inner.Bottom) continue;
                        int to = i + 1 < lines.Count ? lines[i + 1].From : text.Length;
                        string row = text.Substring(l.From, to - l.From).TrimEnd('\n'), safe = Typography.Safe(row);
                        g.DrawStringAA(safe, Typography.FontFor(l.Face, safe), white, new RectangleF(inner.Left, ly, inner.Width + 20, l.H), sf);
                        if (editing && i == line && LineInput.BlinkOn)
                        {
                            float cx = inner.Left + Width(g, sf, row.Substring(0, Math.Min(row.Length, at - l.From)), l.Face);
                            using (var pen = new Pen(IslandSheet.A(SysYellow, a), 1.8f * s)) g.DrawLine(pen, cx + 0.5f, ly + 3 * s, cx + 0.5f, ly + l.H - 3 * s);
                        }
                        // a click places the caret in this line
                        Line hit = l; string whole = row; float x0 = inner.Left;
                        S.AddHit(Rectangle.Round(RectangleF.Intersect(new RectangleF(box.Left, ly, box.Width, l.H), inner)), () =>
                        {
                            float x = S.Pointer.X - x0;
                            int col = 0;
                            using (var probe = IslandCfg.TextDpi(new Bitmap(1, 1))) using (Graphics m = Graphics.FromImage(probe))
                            using (var mf = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.MeasureTrailingSpaces })
                                while (col < whole.Length && Width(m, mf, whole.Substring(0, col + 1), hit.Face) - Width(m, mf, whole.Substring(col, 1), hit.Face) / 2 <= x) col++;
                            caret = hit.From + col; S.Changed();
                        });
                    }
                    g.Restore(state);
                }
                if (text.Length == 0) S.Say(g, "Title", TitleFace, S.Faint(a), new RectangleF(inner.Left + 4, inner.Top, inner.Width - 4, 28 * s));

                float by = box.Bottom + 10 * s, bs = 32 * s;
                RoundButton(g, new RectangleF(left, by, bs, bs), "trash", SysRed, a, false, () => Delete(Note));
                RoundButton(g, new RectangleF(left + bs + 8 * s, by, bs, bs), "pin", SysYellow, a, n != null && n.Pinned, () => Pin(Note));
                S.Say(g, text.Length + (text.Length == 1 ? " character" : " characters"), S.Caption, S.Faint(a), new RectangleF(left, by, w, bs), StringAlignment.Center);
                S.Button(g, new RectangleF(left + w - 84 * s, by, 84 * s, bs), copied ? "Copied" : "Copy", SysYellow, a, Copy);
            }

            static float Width(Graphics g, StringFormat sf, string text, Font face)
            {
                string safe = Typography.Safe(text);
                return safe.Length == 0 ? 0 : g.MeasureString(safe, Typography.FontFor(face, safe), PointF.Empty, sf).Width;
            }

            // Visual lines: the first paragraph is the title; breaks at "\n", otherwise after the last space that fits.
            List<Line> Wrap(Graphics g, StringFormat sf, string text, float max, float s)
            {
                var found = new List<Line>();
                float y = 0, x = 0;
                Font face = TitleFace;
                float h = 28 * s;
                Action<int> add = from => { found.Add(new Line { From = from, Y = y, H = h, Face = face }); y += h; };
                add(0);
                int space = -1;
                for (int i = 0; i < text.Length; i++)
                {
                    char ch = text[i];
                    if (ch == '\n') { face = BodyFace; h = 20 * s; add(i + 1); x = 0; space = -1; continue; }
                    float cw = CharWidth(g, sf, ch, face);
                    x += cw;
                    if (x > max && i > found[found.Count - 1].From)
                    {
                        int at = space >= 0 ? space + 1 : i;
                        if (char.IsLowSurrogate(text[at])) at--;
                        add(at);
                        x = 0; space = -1;
                        for (int k = at; k <= i; k++) x += CharWidth(g, sf, text[k], face);
                    }
                    if (ch == ' ') space = i;
                }
                return found;
            }

            float CharWidth(Graphics g, StringFormat sf, char ch, Font face)
            {
                long key = ch + (face == TitleFace ? 0x100000L : 0);
                float w;
                if (!widths.TryGetValue(key, out w)) widths[key] = w = char.IsSurrogate(ch) ? face.Size * 0.8f : Width(g, sf, ch.ToString(), face);
                return w;
            }

            // The picture test hook's way into the editor.
            public static bool ShotEditor;
            void OpenForShot()
            {
                if (!ShotEditor || editing || QuickNotes.Current == null) return;
                editing = true; slide.Snap(1); id = QuickNotes.Current.Id; caret = Body.Length;
            }
        }
    }

    // "--quicknote-shot <folder>": pictures of the list and the editor with sample notes (never the real ones), then exits.
    static class QuickNoteShot
    {
        public static int Run(string dir)
        {
            try
            {
                Typography.Configure(AppPaths.Config);
                Directory.CreateDirectory(dir);
                QuickNotes.Folder = Path.Combine(dir, "sample-data");
                Directory.CreateDirectory(QuickNotes.Folder);
                File.Delete(Path.Combine(QuickNotes.Folder, "quick-notes.json"));
                File.WriteAllText(Path.Combine(QuickNotes.Folder, "widget-note.txt"), "Shopping list\r\nMilk, eggs, coffee beans and a very long line that has to wrap onto the next line of the editor.\r\nBread");
                int migrated = QuickNotes.All.Count;
                NoteItem n = QuickNotes.Create(); QuickNotes.Write(n, "Video ideas\r\nWindows dock walkthrough"); n.Pinned = true;
                QuickNotes.Write(QuickNotes.Create(), "Meeting notes\r\nShip on Friday");
                QuickNotes.Select(QuickNotes.All[0]);
                Thread.Sleep(1100); // reread from disk
                File.WriteAllText(Path.Combine(dir, "result.txt"), "migrated " + migrated + ", reloaded " + QuickNotes.All.Count);
                foreach (float s in new[] { 1f, 1.25f })
                {
                    string tag = s == 1f ? "100" : "125";
                    IslandSheet.SaveOne("note", Path.Combine(dir, "list" + tag + ".png"), s);
                    IslandForm.QuickNoteView.ShotEditor = true;
                    IslandSheet.SaveOne("note", Path.Combine(dir, "editor" + tag + ".png"), s);
                    IslandForm.QuickNoteView.ShotEditor = false;
                }
                return 0;
            }
            catch (Exception e) { File.WriteAllText(Path.Combine(dir, "error.txt"), e.ToString()); return 1; }
        }
    }
}
