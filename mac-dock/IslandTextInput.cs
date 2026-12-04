// The one single-line text field of the island's custom-drawn inputs: text, blinking caret, selection, arrows,
// Home/End, Backspace/Delete, Ctrl+A/C/X/V and clicking to place the caret. Fed by ordinary window key events.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MacDock
{
    sealed class LineInput
    {
        string text = "";
        int caret, anchor;          // the selection runs between them
        readonly int max;
        float scroll;
        // the last drawing, for placing the caret by click
        RectangleF drawnBox;
        Font drawnFont;

        public LineInput(int max) { this.max = max; }

        public string Text { get { return text; } }
        public string State { get { return text + "|" + caret + "|" + anchor; } }
        public static bool BlinkOn { get { return Environment.TickCount / 530 % 2 == 0; } }

        // Takes a value changed elsewhere; the caret goes to its end.
        public void Sync(string value)
        {
            value = value ?? "";
            if (value == text) return;
            text = value; caret = anchor = text.Length;
        }

        public void Clear() { text = ""; caret = anchor = 0; scroll = 0; }

        bool Selected { get { return caret != anchor; } }

        void DeleteSelection()
        {
            int from = Math.Min(caret, anchor), to = Math.Max(caret, anchor);
            text = text.Remove(from, to - from);
            caret = anchor = from;
        }

        public void Insert(string add)
        {
            add = add.Replace("\r", "").Replace('\n', ' ').Replace('\t', ' ');
            if (Selected) DeleteSelection();
            if (text.Length + add.Length > max) add = add.Substring(0, Math.Max(0, max - text.Length));
            text = text.Insert(caret, add);
            caret += add.Length; anchor = caret;
        }

        public void Type(char c) { if (!char.IsControl(c)) Insert(c.ToString()); }

        int Step(int at, int dir)
        {
            int to = at + dir;
            if (to > 0 && to < text.Length && char.IsLowSurrogate(text[to])) to += dir; // a surrogate pair is one character
            return Math.Max(0, Math.Min(text.Length, to));
        }

        // True when the key was an editing key. Return, Escape and Tab are left to the owner.
        public bool Key(Keys key)
        {
            Keys k = key & Keys.KeyCode;
            bool shift = (key & Keys.Shift) != 0, ctrl = (key & Keys.Control) != 0 && (key & Keys.Alt) == 0; // AltGr types characters
            switch (k)
            {
                case Keys.Left: caret = !shift && Selected ? Math.Min(caret, anchor) : ctrl ? 0 : Step(caret, -1); break;
                case Keys.Right: caret = !shift && Selected ? Math.Max(caret, anchor) : ctrl ? text.Length : Step(caret, 1); break;
                case Keys.Home: caret = 0; break;
                case Keys.End: caret = text.Length; break;
                case Keys.Back:
                    if (!Selected) anchor = ctrl ? 0 : Step(caret, -1);
                    DeleteSelection(); return true;
                case Keys.Delete:
                    if (!Selected) anchor = ctrl ? text.Length : Step(caret, 1);
                    DeleteSelection(); return true;
                case Keys.A: if (!ctrl) return false; anchor = 0; caret = text.Length; return true;
                case Keys.C:
                case Keys.X:
                    if (!ctrl) return false;
                    if (Selected)
                    {
                        try { Clipboard.SetText(text.Substring(Math.Min(caret, anchor), Math.Abs(caret - anchor))); if (k == Keys.X) DeleteSelection(); }
                        catch (Exception e) { Program.Log("Text copy: " + e.Message); }
                    }
                    return true;
                case Keys.V:
                    if (!ctrl) return false;
                    try { if (Clipboard.ContainsText()) Insert(Clipboard.GetText()); }
                    catch (Exception e) { Program.Log("Text paste: " + e.Message); }
                    return true;
                default: return false;
            }
            if (!shift) anchor = caret;
            return true;
        }

        static StringFormat Measure()
        {
            var sf = new StringFormat(StringFormat.GenericTypographic) { LineAlignment = StringAlignment.Center };
            sf.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoClip;
            return sf;
        }

        static float Width(Graphics g, string s, Font f, StringFormat sf)
        {
            if (s.Length == 0) return 0;
            string safe = Typography.Safe(s);
            return g.MeasureString(safe, Typography.FontFor(f, safe), PointF.Empty, sf).Width;
        }

        // box: the area for the text (one line, centred in it). Long text scrolls to keep the caret in view.
        public void Draw(Graphics g, RectangleF box, Font font, Color ink, Color accent, Color hintInk, string hint, bool focused)
        {
            drawnBox = box; drawnFont = font;
            var state = g.Save();
            g.SetClip(RectangleF.Inflate(box, 2, 0), CombineMode.Intersect);
            float line = Math.Min(box.Height, font.GetHeight(g) + 4), top = box.Top + (box.Height - line) / 2;
            using (var sf = Measure())
            {
                float cx = Width(g, text.Substring(0, caret), font, sf);
                if (!focused) scroll = 0;
                else if (cx - scroll > box.Width - 3) scroll = cx - box.Width + 3;
                else if (cx - scroll < 0) scroll = cx;
                if (Width(g, text, font, sf) <= box.Width - 3) scroll = 0;
                if (focused && Selected)
                {
                    float other = Width(g, text.Substring(0, anchor), font, sf);
                    using (var b = new SolidBrush(Color.FromArgb(ink.A * 140 / 255, 10, 132, 255)))
                        g.FillRectangle(b, box.Left - scroll + Math.Min(cx, other), top, Math.Abs(cx - other), line);
                }
                if (text.Length == 0 && hint != null)
                    using (var b = new SolidBrush(hintInk))
                        g.DrawStringAA(hint, font, b, new RectangleF(box.Left + (focused ? 4 : 0), top, box.Width, line), sf);
                else
                {
                    string safe = Typography.Safe(text);
                    using (var b = new SolidBrush(ink))
                        g.DrawStringAA(safe, Typography.FontFor(font, safe), b, new RectangleF(box.Left - scroll, top, 100000, line), sf);
                }
                if (focused && BlinkOn)
                    using (var p = new Pen(accent, 1.8f)) g.DrawLine(p, box.Left - scroll + cx + 0.5f, top + 1, box.Left - scroll + cx + 0.5f, top + line - 1);
            }
            g.Restore(state);
        }

        // Places the caret where x falls in the last drawing.
        public void Click(float x)
        {
            if (drawnFont == null) return;
            using (var bmp = IslandCfg.TextDpi(new Bitmap(1, 1)))
            using (Graphics g = Graphics.FromImage(bmp))
            using (var sf = Measure())
            {
                Typography.Prepare(g);
                float want = x - drawnBox.Left + scroll, before = 0;
                int at = 0;
                while (at < text.Length)
                {
                    int next = Step(at, 1);
                    float w = Width(g, text.Substring(0, next), drawnFont, sf);
                    if ((before + w) / 2 > want) break;
                    before = w; at = next;
                }
                caret = anchor = at;
            }
        }
    }
}
