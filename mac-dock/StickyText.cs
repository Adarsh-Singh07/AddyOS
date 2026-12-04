// A sticky note's rich text, after macOS Stickies and Notes. The widget's Data stays "paper|text"; formatting, when
// there is any, follows the text after U+0002, so notes written before it read exactly as they did.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Text;

namespace MacDock
{
    sealed class RichText
    {
        // A character's style: flags, text colour (bits 4-7), highlight (8-11), size steps -2..4 (12-14, two's complement).
        public const int Bold = 1, Italic = 2, Underline = 4, Strike = 8;
        public static int Colour(int s) { return (s >> 4) & 15; }
        public static int Mark(int s) { return (s >> 8) & 15; }
        public static int Size(int s) { int v = (s >> 12) & 7; return v > 4 ? v - 8 : v; }
        public static int WithColour(int s, int c) { return (s & ~0xF0) | (c << 4); }
        public static int WithMark(int s, int m) { return (s & ~0xF00) | (m << 8); }
        public static int WithSize(int s, int n) { return (s & ~0x7000) | ((Math.Max(-2, Math.Min(4, n)) & 7) << 12); }

        // A paragraph's style: heading (bits 0-1: body, title, heading), list (2-4: none, bullet, number, box, ticked), alignment (5-6).
        public const int Bullet = 1, Number = 2, Box = 3, Ticked = 4;
        public static int Heading(int p) { return p & 3; }
        public static int List(int p) { return (p >> 2) & 7; }
        public static int Align(int p) { return (p >> 5) & 3; }
        public static int WithHeading(int p, int h) { return (p & ~3) | h; }
        public static int WithList(int p, int l) { return (p & ~0x1C) | (l << 2); }
        public static int WithAlign(int p, int a) { return (p & ~0x60) | (a << 5); }

        public string Text = "";                            // "\n" line ends
        public List<int> Styles = new List<int>();          // one per character
        public List<int> Paras = new List<int> { 0 };       // one per line

        public RichText Clone() { return new RichText { Text = Text, Styles = new List<int>(Styles), Paras = new List<int>(Paras) }; }

        static int Lines(string s, int from, int to) { int n = 0; for (int i = from; i < to; i++) if (s[i] == '\n') n++; return n; }
        public int ParaOf(int at) { return Lines(Text, 0, at); }
        public int LineStart(int at) { return at <= 0 ? 0 : Text.LastIndexOf('\n', at - 1) + 1; }
        public int LineEnd(int at) { int n = Text.IndexOf('\n', at); return n < 0 ? Text.Length : n; }

        public void Replace(int from, int to, string add, int style)
        {
            int line = ParaOf(from), gone = Lines(Text, from, to), fresh = Lines(add, 0, add.Length);
            Paras.RemoveRange(line + 1, gone);
            int next = Paras[line];
            if (List(next) == Ticked) next = WithList(next, Box);
            next = WithHeading(next, 0);
            for (int i = 0; i < fresh; i++) Paras.Insert(line + 1, next);
            Styles.RemoveRange(from, to - from);
            Styles.InsertRange(from, Enumerable.Repeat(style, add.Length));
            Text = Text.Substring(0, from) + add + Text.Substring(to);
        }

        // Text changed outside the editor: the unchanged ends keep their formatting.
        public void SetPlain(string t)
        {
            int a = 0, b = 0;
            while (a < Text.Length && a < t.Length && Text[a] == t[a]) a++;
            while (b < Text.Length - a && b < t.Length - a && Text[Text.Length - 1 - b] == t[t.Length - 1 - b]) b++;
            Replace(a, Text.Length - b, t.Substring(a, t.Length - b - a), a > 0 ? Styles[a - 1] : 0);
        }

        public static RichText Load(string text, string format)
        {
            var r = new RichText { Text = text.Replace("\u0002", "") };
            r.Styles = Enumerable.Repeat(0, r.Text.Length).ToList();
            r.Paras = Enumerable.Repeat(0, Lines(r.Text, 0, r.Text.Length) + 1).ToList();
            string[] part = (format ?? "").Split('|');      // "count*style,...|para,..."
            if (part.Length != 2) return r;
            int at = 0, n, v;
            foreach (string run in part[0].Split(','))
            {
                string[] kv = run.Split('*');
                if (kv.Length != 2 || !int.TryParse(kv[0], out n) || !int.TryParse(kv[1], out v)) continue;
                while (n-- > 0 && at < r.Styles.Count) r.Styles[at++] = v;
            }
            string[] paras = part[1].Split(',');
            for (int i = 0; i < paras.Length && i < r.Paras.Count; i++) if (int.TryParse(paras[i], out v)) r.Paras[i] = v;
            return r;
        }

        // Empty when everything is plain.
        public string Format()
        {
            if (Styles.All(s => s == 0) && Paras.All(p => p == 0)) return "";
            var b = new StringBuilder();
            for (int i = 0, j; i < Styles.Count; i = j)
            {
                for (j = i + 1; j < Styles.Count && Styles[j] == Styles[i]; j++) { }
                if (b.Length > 0) b.Append(',');
                b.Append(j - i).Append('*').Append(Styles[i]);
            }
            return b.Append('|').Append(string.Join(",", Paras.Select(p => p.ToString(CultureInfo.InvariantCulture)).ToArray())).ToString();
        }
    }

    // Where every character of a note sits at one width, and its drawing.
    sealed class RichLayout
    {
        public sealed class Row { public int From, To, Para; public float X, Y, H, Px; public bool First; public int Number; }

        public static readonly Color[] Inks = { Color.Empty, Color.FromArgb(215, 38, 30), Color.FromArgb(214, 104, 0), Color.FromArgb(24, 130, 52), Color.FromArgb(0, 92, 200), Color.FromArgb(128, 52, 180), Color.FromArgb(200, 32, 110), Color.FromArgb(105, 105, 112), Color.White, Color.FromArgb(126, 84, 40) };
        public static readonly Color[] Marks = { Color.Empty, Color.FromArgb(150, 255, 214, 0), Color.FromArgb(150, 255, 105, 160), Color.FromArgb(150, 70, 210, 90), Color.FromArgb(150, 70, 160, 255), Color.FromArgb(150, 170, 110, 255), Color.FromArgb(160, 255, 140, 30) };

        static readonly Graphics probe = MakeProbe();
        static readonly StringFormat Tight = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip | StringFormatFlags.MeasureTrailingSpaces };
        static readonly Dictionary<string, float> widths = new Dictionary<string, float>();
        static Graphics MakeProbe() { Graphics g = Graphics.FromImage(new Bitmap(1, 1)); g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias; return g; }

        public readonly RichText Doc;
        public readonly List<Row> Rows = new List<Row>();
        public readonly float Height;
        readonly float basePx, width;

        float PxOf(int style, int para) { int h = RichText.Heading(para); return Math.Max(basePx * 0.6f, (basePx * (h == 1 ? 1.5f : h == 2 ? 1.22f : 1f)) + RichText.Size(style) * basePx / 6f); }
        static FontStyle Face(int style, int para) { return ((style & RichText.Bold) != 0 || RichText.Heading(para) > 0 ? FontStyle.Bold : FontStyle.Regular) | ((style & RichText.Italic) != 0 ? FontStyle.Italic : 0); }

        static float Measure(string s, float px, FontStyle face)
        {
            if (s.Length == 0) return 0;
            string key = s.Length <= 2 ? s + "|" + px + "|" + (int)face : null;
            float w;
            if (key != null && widths.TryGetValue(key, out w)) return w;
            string safe = Typography.Safe(s);
            using (Font f = Typography.Pixel(px, face, safe)) w = probe.MeasureString(safe, f, PointF.Empty, Tight).Width;
            if (key != null) widths[key] = w;
            return w;
        }

        public RichLayout(RichText doc, float basePx, float width)
        {
            Doc = doc; this.basePx = basePx; this.width = width;
            string t = doc.Text;
            float y = 0;
            int from = 0, number = 0;
            for (int p = 0; p < doc.Paras.Count; p++)
            {
                int para = doc.Paras[p], end = doc.LineEnd(from), list = RichText.List(para);
                number = list == RichText.Number ? number + 1 : 0;
                float indent = list > 0 ? basePx * 1.6f : 0, max = width - indent;
                int at = from;
                bool first = true;
                do
                {
                    float x = 0;
                    int i = at, space = -1;
                    while (i < end)
                    {
                        int len = char.IsHighSurrogate(t[i]) && i + 1 < end ? 2 : 1;
                        x += Measure(t.Substring(i, len), PxOf(doc.Styles[i], para), Face(doc.Styles[i], para));
                        if (x > max && i > at) break;
                        if (t[i] == ' ') space = i + 1;
                        i += len;
                    }
                    if (i < end && space > at) i = space;
                    float px = at == i ? PxOf(at > from ? doc.Styles[at - 1] : 0, para) : 0;
                    for (int k = at; k < i; k++) px = Math.Max(px, PxOf(doc.Styles[k], para));
                    var row = new Row { From = at, To = i, Para = p, Y = y, Px = px, H = (float)Math.Round(px * 1.42f), First = first, Number = number };
                    float wide = 0;
                    foreach (var run in Runs(row)) wide += run.Item3;
                    int align = RichText.Align(para);
                    row.X = indent + (align == 1 ? Math.Max(0, (max - wide) / 2) : align == 2 ? Math.Max(0, max - wide) : 0);
                    Rows.Add(row);
                    y += row.H; at = i; first = false;
                }
                while (at < end);
                from = end + 1;
            }
            Height = y;
        }

        // The stretches of one style in a row: start, end, width.
        IEnumerable<Tuple<int, int, float>> Runs(Row row)
        {
            int para = Doc.Paras[row.Para];
            for (int i = row.From, j; i < row.To; i = j)
            {
                for (j = i + 1; j < row.To && Doc.Styles[j] == Doc.Styles[i]; j++) { }
                yield return Tuple.Create(i, j, Measure(Doc.Text.Substring(i, j - i), PxOf(Doc.Styles[i], para), Face(Doc.Styles[i], para)));
            }
        }

        public int RowOf(int at) { for (int i = Rows.Count - 1; i > 0; i--) if (Rows[i].From <= at) return i; return 0; }

        public float XOf(Row row, int at)
        {
            float x = row.X;
            int para = Doc.Paras[row.Para];
            foreach (var run in Runs(row))
            {
                if (at >= run.Item2) { x += run.Item3; continue; }
                return x + Measure(Doc.Text.Substring(run.Item1, Math.Max(0, at - run.Item1)), PxOf(Doc.Styles[run.Item1], para), Face(Doc.Styles[run.Item1], para));
            }
            return x;
        }

        // The character position nearest x in a row (a wrapped row's end belongs to the next row).
        public int At(int index, float x)
        {
            Row row = Rows[index];
            bool wrapped = index + 1 < Rows.Count && Rows[index + 1].Para == row.Para;
            int last = wrapped ? Math.Max(row.From, row.To - 1) : row.To, best = row.From;
            float off = float.MaxValue;
            for (int i = row.From; i <= last; i++)
            {
                if (i < Doc.Text.Length && char.IsLowSurrogate(Doc.Text[i])) continue;
                float d = Math.Abs(XOf(row, i) - x);
                if (d < off) { off = d; best = i; }
            }
            return best;
        }

        public RectangleF CheckBox(Row row, PointF origin)
        {
            float s = basePx * 0.95f;
            return new RectangleF(origin.X + row.X - basePx * 1.5f, origin.Y + row.Y + (row.H - s) / 2, s, s);
        }

        public void Draw(Graphics g, PointF origin, RectangleF clip, Color ink, int selFrom, int selTo, int caret)
        {
            GraphicsState state = g.Save();
            g.SetClip(clip, CombineMode.Intersect);
            for (int r = 0; r < Rows.Count; r++)
            {
                Row row = Rows[r];
                float top = origin.Y + row.Y;
                if (top + row.H < clip.Top || top > clip.Bottom) continue;
                int para = Doc.Paras[row.Para], list = RichText.List(para);
                if (list > 0 && row.First) Marker(g, row, origin, ink, list);
                if (selTo > selFrom && selFrom <= row.To && selTo > row.From)
                {
                    float a = XOf(row, Math.Max(selFrom, row.From)), b = XOf(row, Math.Min(selTo, row.To));
                    if (selTo > row.To) b += basePx * 0.3f;
                    using (var brush = new SolidBrush(Color.FromArgb(70, 0, 110, 255))) g.FillRectangle(brush, origin.X + a, top, b - a, row.H);
                }
                float x = origin.X + row.X;
                foreach (var run in Runs(row))
                {
                    int style = Doc.Styles[run.Item1];
                    float px = PxOf(style, para), y = top + (row.H - row.Px * 1.25f) / 2 + (row.Px - px) * 0.95f;
                    Color c = RichText.Colour(style) > 0 && RichText.Colour(style) < Inks.Length ? Inks[RichText.Colour(style)] : ink;
                    if (list == RichText.Ticked) c = Color.FromArgb(120, c);
                    int m = RichText.Mark(style);
                    if (m > 0 && m < Marks.Length) using (var brush = new SolidBrush(Marks[m])) g.FillRectangle(brush, x, y, run.Item3, px * 1.25f);
                    string safe = Typography.Safe(Doc.Text.Substring(run.Item1, run.Item2 - run.Item1));
                    using (Font f = Typography.Pixel(px, Face(style, para), safe))
                    using (var brush = new SolidBrush(c)) g.DrawStringAA(safe, f, brush, new PointF(x, y), Tight);
                    using (var pen = new Pen(c, Math.Max(1f, px / 14f)))
                    {
                        if ((style & RichText.Underline) != 0) g.DrawLine(pen, x, y + px * 1.13f, x + run.Item3, y + px * 1.13f);
                        if ((style & RichText.Strike) != 0) g.DrawLine(pen, x, y + px * 0.68f, x + run.Item3, y + px * 0.68f);
                    }
                    x += run.Item3;
                }
                if (caret >= 0 && r == RowOf(caret))
                {
                    float cx = origin.X + XOf(row, caret);
                    using (var pen = new Pen(ink, 1.6f)) g.DrawLine(pen, cx, top + 2, cx, top + row.H - 2);
                }
            }
            g.Restore(state);
        }

        void Marker(Graphics g, Row row, PointF origin, Color ink, int list)
        {
            RectangleF box = CheckBox(row, origin);
            float cx = box.Left + box.Width / 2, cy = box.Top + box.Height / 2;
            if (list == RichText.Bullet) { using (var b = new SolidBrush(ink)) g.FillEllipse(b, cx - basePx * 0.16f, cy - basePx * 0.16f, basePx * 0.32f, basePx * 0.32f); }
            else if (list == RichText.Number)
            {
                using (Font f = Typography.Pixel(basePx * 0.95f, FontStyle.Regular, "0"))
                using (var b = new SolidBrush(ink))
                using (var sf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip })
                    g.DrawStringAA(row.Number + ".", f, b, new RectangleF(box.Left - basePx, box.Top, box.Width + basePx * 1.2f, box.Height), sf);
            }
            else if (list == RichText.Box) { using (var pen = new Pen(Color.FromArgb(150, ink), 1.5f)) g.DrawEllipse(pen, box); }
            else
            {
                using (var b = new SolidBrush(Color.FromArgb(235, 160, 0))) g.FillEllipse(b, box);
                using (var pen = new Pen(Color.White, basePx * 0.13f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    g.DrawLines(pen, new[] { new PointF(cx - box.Width * 0.24f, cy), new PointF(cx - box.Width * 0.06f, cy + box.Height * 0.2f), new PointF(cx + box.Width * 0.26f, cy - box.Height * 0.2f) });
            }
        }
    }
}
