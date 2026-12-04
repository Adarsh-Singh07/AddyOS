// One way to put a label in a button: centred across, and centred down by the height of the capitals rather than by the
// font's line box (which leaves the text sitting low).

using System;
using System.Drawing;

namespace MacDock
{
    sealed partial class IslandForm
    {
        const float CapHeight = 0.72f;      // of the em, for the UI faces used here

        static void ButtonLabel(Graphics g, string text, Font font, Brush brush, RectangleF r)
        {
            FontFamily family = font.FontFamily;
            float line = family.GetLineSpacing(font.Style), em = font.GetHeight(g) * family.GetEmHeight(font.Style) / Math.Max(1, line);
            float ascent = em * family.GetCellAscent(font.Style) / family.GetEmHeight(font.Style);
            float baseline = r.Top + r.Height / 2f + em * CapHeight / 2f;
            using (var sf = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip })
                {
                var state = FitText(g, text, font, RectangleF.Inflate(r, -4, 0));
                g.DrawStringAA(text, font, brush, new RectangleF(r.Left - 4, baseline - ascent, r.Width + 8, font.GetHeight(g) + 4), sf);
                g.Restore(state);
            }
        }
    }
}
