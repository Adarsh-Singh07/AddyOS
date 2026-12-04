// The Quick Note Smart Stack card: the Quick Note widget's note, typed and edited right in the island.
// Click the text to type; it saves on every change. Ordinary window focus and key events only.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class IslandForm
    {
        const int NoteLimit = 20000;
        bool noteTyping, noteCaretOn;
        int noteCaret, noteTop;                     // caret: index into the text with "\n" line ends; top: first line shown
        string noteUndo;                            // what Clear removed, until the next change
        double noteCopiedT = -10;
        IntPtr noteBack;                            // the window that had the keyboard before
        System.Windows.Forms.Timer noteTimer;
        readonly Dictionary<char, float> noteWidths = new Dictionary<char, float>();

        static string NoteText { get { return QuickNote.Text.Replace("\r\n", "\n").Replace('\r', '\n'); } }

        void DrawNoteCard(IslandCardContext c, RectangleF r)
        {
            float s = c.Scale;
            Graphics g = c.G;
            string text = NoteText;
            CardHeader(c, r, "note", "Quick Note", SysYellow);
            bool copied = IslandTime.Now - noteCopiedT < 1.2;
            CardButton(c, r.Right - 18, r.Top + 17 * s, 56 * s, 24 * s, noteUndo != null ? "Undo" : "Clear", NoteClear);
            CardButton(c, r.Right - 18 - 62 * s, r.Top + 17 * s, 56 * s, 24 * s, copied ? "Copied" : "Copy", NoteCopy);

            var box = new RectangleF(r.Left + 18, r.Top + 32 * s, r.Width - 36, r.Height - 34 * s);
            float lh = 18 * s;
            int rows = Math.Max(1, (int)(box.Height / lh));
            List<int> starts = NoteWrap(g, text, box.Width - 4);
            int caret = Math.Max(0, Math.Min(text.Length, noteCaret));
            int caretLine = starts.Count - 1;
            while (caretLine > 0 && starts[caretLine] > caret) caretLine--;
            int top = 0;
            if (noteTyping)
            {
                // The shown lines follow the caret.
                if (caretLine < noteTop) noteTop = caretLine;
                if (caretLine >= noteTop + rows) noteTop = caretLine - rows + 1;
                top = noteTop = Math.Max(0, Math.Min(noteTop, Math.Max(0, starts.Count - rows)));
            }

            var lines = new List<KeyValuePair<int, string>>(); // start index, text: for placing the caret by click
            using (var sf = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoClip, LineAlignment = StringAlignment.Center })
            {
                if (text.Length == 0 && !noteTyping) CardText(c, "Click to type a note", bodyFont, Secondary, box.Left, box.Top, box.Width, lh);
                for (int i = top; i < starts.Count && i < top + rows; i++)
                {
                    int from = starts[i], to = i + 1 < starts.Count ? starts[i + 1] : text.Length;
                    string line = text.Substring(from, to - from).TrimEnd('\n');
                    lines.Add(new KeyValuePair<int, string>(from, line));
                    float y = box.Top + (i - top) * lh;
                    bool more = !noteTyping && i == top + rows - 1 && i + 1 < starts.Count;
                    string shown = Typography.Safe(more ? line.TrimEnd() + "…" : line);
                    Font f = Typography.FontFor(bodyFont, shown);
                    g.DrawStringAA(shown, f, c.White, new RectangleF(box.Left, y, box.Width + 20, lh), sf);
                    if (noteTyping && noteCaretOn && i == caretLine)
                    {
                        string before = Typography.Safe(line.Substring(0, Math.Min(line.Length, caret - from)));
                        float x = box.Left + (before.Length == 0 ? 0 : g.MeasureString(before, f, PointF.Empty, sf).Width);
                        using (var p = new Pen(c.Fade(SysYellow), 1.6f * s)) g.DrawLine(p, x + 0.5f, y + 2 * s, x + 0.5f, y + lh - 2 * s);
                    }
                }
            }

            var hit = Rectangle.Round(new RectangleF(box.Left - 4, box.Top, box.Width + 8, box.Height));
            c.AddHit(hit, () => NoteClick(box, lh, lines));
        }

        // Where each shown line begins: breaks at "\n", otherwise after the last space that fits.
        List<int> NoteWrap(Graphics g, string text, float width)
        {
            var starts = new List<int> { 0 };
            int space = -1;
            float x = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch == '\n') { starts.Add(i + 1); x = 0; space = -1; continue; }
                x += NoteWidth(g, ch);
                if (x > width && i > starts[starts.Count - 1])
                {
                    int at = space >= 0 ? space + 1 : i;
                    if (char.IsLowSurrogate(text[at])) at--;
                    starts.Add(at);
                    x = 0; space = -1;
                    for (int k = at; k <= i; k++) x += NoteWidth(g, text[k]);
                }
                if (ch == ' ') space = i;
            }
            return starts;
        }

        float NoteWidth(Graphics g, char ch)
        {
            float w;
            if (noteWidths.TryGetValue(ch, out w)) return w;
            string t = Typography.Safe(ch.ToString());
            using (var sf = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.MeasureTrailingSpaces })
                w = char.IsSurrogate(ch) ? bodyFont.Size * 0.8f : g.MeasureString(t, Typography.FontFor(bodyFont, t), PointF.Empty, sf).Width;
            return noteWidths[ch] = w;
        }

        void NoteClick(RectangleF box, float lh, List<KeyValuePair<int, string>> lines)
        {
            Point p = PointToClient(Cursor.Position);
            string text = NoteText;
            noteCaret = text.Length;
            int row = (int)((p.Y - box.Top) / lh);
            if (row >= 0 && row < lines.Count)
                using (var probe = IslandCfg.TextDpi(new Bitmap(1, 1))) using (Graphics g = Graphics.FromImage(probe))
                {
                    float x = box.Left;
                    int col = 0;
                    string line = lines[row].Value;
                    while (col < line.Length && x + NoteWidth(g, line[col]) / 2 < p.X) x += NoteWidth(g, line[col++]);
                    noteCaret = Math.Min(text.Length, lines[row].Key + col);
                }
            NoteStart();
        }

        void NoteStart()
        {
            if (noteTimer == null)
            {
                noteTimer = new System.Windows.Forms.Timer { Interval = 265 };
                int tick = 0;
                noteTimer.Tick += (s, e) => NoteTick(++tick);
                KeyPress += NoteKeyPress;
            }
            if (!noteTyping)
            {
                IntPtr front = Win32.GetForegroundWindow();
                if (front != Handle) noteBack = front;
                noteTyping = true;
            }
            // The island never activates by itself; a click on the note asks for the keyboard.
            Activate(); EditForeground(Handle); Focus();
            lastHover = DateTime.Now.AddSeconds(2);
            noteCaretOn = true;
            noteTimer.Start();
            NoteRepaint();
        }

        void NoteStop(bool giveBack)
        {
            if (!noteTyping) return;
            noteTyping = false;
            noteTimer.Stop();
            if (giveBack && noteBack != IntPtr.Zero && Win32.GetForegroundWindow() == Handle) EditForeground(noteBack);
            lastHover = DateTime.Now;
            NoteRepaint();
        }

        // Keeps the panel open and blinks the caret; typing ends when the keyboard or the card goes elsewhere.
        void NoteTick(int tick)
        {
            if (mode != Mode.Panel || editing || !CardOnScreen("note") || Win32.GetForegroundWindow() != Handle) { NoteStop(false); return; }
            lastHover = DateTime.Now.AddSeconds(2);
            if (tick % 2 == 0) { noteCaretOn = !noteCaretOn; NoteRepaint(); }
        }

        void NoteRepaint()
        {
            Surface old;
            if (slides.TryGetValue("note", out old)) { old.Dispose(); slides.Remove("note"); }
            Wake();
        }

        void NoteSet(string text, int caret)
        {
            QuickNote.Text = text.Replace("\n", "\r\n");
            noteCaret = Math.Max(0, Math.Min(text.Length, caret));
            noteUndo = null;
            noteCaretOn = true;
            NoteRepaint();
        }

        void NoteInsert(string s)
        {
            string t = NoteText;
            int at = Math.Min(noteCaret, t.Length);
            if (t.Length + s.Length > NoteLimit) s = s.Substring(0, Math.Max(0, Math.Min(s.Length, NoteLimit - t.Length)));
            if (s.Length > 0) NoteSet(t.Insert(at, s), at + s.Length);
        }

        void NoteClear()
        {
            if (noteUndo != null) { string back = noteUndo; NoteSet(back, back.Length); return; }
            string t = NoteText;
            if (t.Length == 0) return;
            NoteSet("", 0);
            noteUndo = t;
            NoteRepaint();
        }

        void NoteCopy()
        {
            string t = QuickNote.Text;
            if (t.Length == 0) return;
            try { Clipboard.SetText(t); noteCopiedT = IslandTime.Now; }
            catch (Exception e) { Program.Log("Quick note copy: " + e.Message); }
            NoteRepaint();
        }

        void NoteKeyPress(object sender, KeyPressEventArgs e)
        {
            if (!noteTyping || char.IsControl(e.KeyChar)) return;
            NoteInsert(e.KeyChar.ToString());
            e.Handled = true;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (SearchKey(keyData)) return true;
            if (!noteTyping) return base.ProcessCmdKey(ref msg, keyData);
            bool ctrl = (keyData & Keys.Control) != 0 && (keyData & Keys.Alt) == 0; // AltGr types characters
            string t = NoteText;
            int at = Math.Min(noteCaret, t.Length);
            // One character back or forward, keeping surrogate pairs together.
            int prev = at - (at > 1 && char.IsLowSurrogate(t[at - 1]) ? 2 : at > 0 ? 1 : 0);
            int next = at + (at < t.Length - 1 && char.IsHighSurrogate(t[at]) ? 2 : at < t.Length ? 1 : 0);
            switch (keyData & Keys.KeyCode)
            {
                case Keys.Escape: NoteStop(true); return true;
                case Keys.Return: NoteInsert("\n"); return true;
                case Keys.Back: if (at > 0) NoteSet(t.Remove(prev, at - prev), prev); return true;
                case Keys.Delete: if (at < t.Length) NoteSet(t.Remove(at, next - at), at); return true;
                case Keys.Left: noteCaret = prev; break;
                case Keys.Right: noteCaret = next; break;
                case Keys.Home: noteCaret = at == 0 ? 0 : t.LastIndexOf('\n', at - 1) + 1; break;
                case Keys.End: { int n = t.IndexOf('\n', at); noteCaret = n < 0 ? t.Length : n; break; }
                case Keys.Up:
                case Keys.Down:
                    using (var probe = IslandCfg.TextDpi(new Bitmap(1, 1))) using (Graphics g = Graphics.FromImage(probe))
                    {
                        List<int> starts = NoteWrap(g, t, 420 - 2 * IslandTheme.CardInset + 8 - 40);
                        int line = starts.Count - 1;
                        while (line > 0 && starts[line] > at) line--;
                        int to = line + ((keyData & Keys.KeyCode) == Keys.Up ? -1 : 1);
                        if (to >= 0 && to < starts.Count)
                        {
                            int end = to + 1 < starts.Count ? starts[to + 1] - 1 : t.Length;
                            noteCaret = Math.Max(starts[to], Math.Min(end, starts[to] + at - starts[line]));
                        }
                    }
                    break;
                case Keys.C: if (ctrl) { NoteCopy(); return true; } return base.ProcessCmdKey(ref msg, keyData);
                case Keys.V:
                    if (!ctrl) return base.ProcessCmdKey(ref msg, keyData);
                    try { if (Clipboard.ContainsText()) NoteInsert(Clipboard.GetText().Replace("\r", "").Replace('\t', ' ')); }
                    catch (Exception e) { Program.Log("Quick note paste: " + e.Message); }
                    return true;
                default: return base.ProcessCmdKey(ref msg, keyData);
            }
            noteCaretOn = true;
            NoteRepaint();
            return true;
        }
    }
}
