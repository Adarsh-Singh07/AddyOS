// The Focus tab's row layout, shared by all its rows: icon column, then a title and subtitle block centred on the
// row's middle line, which is also where the buttons sit.

using System.Drawing;

namespace MacDock
{
    sealed partial class IslandForm
    {
        float FocusIconX(RectangleF pill) { return pill.Left + IslandTheme.CardInset + 18; }
        float FocusRight(RectangleF pill) { return pill.Right - IslandTheme.CardInset - 6; }

        // textRight: where the row's leftmost button begins.
        void FocusRowText(Graphics g, RectangleF pill, float top, string glyph, Color tint, string title, string sub, float textRight, Brush white, Brush gray, int alpha)
        {
            float cy = top + FocusRowH / 2f, ix = FocusIconX(pill), x = ix + 20 * Ds, w = textRight - 8 - x;
            if (glyph == "target") IslandGlyphs.DrawSharp(g, glyph, ix, cy, 0.8f * Ds, A(tint, alpha));
            else IslandSharp.Cc(g, glyph, ix, cy, 0.8f * Ds, A(tint, alpha));
            float th = 18 * Ds, sh = 16 * Ds, y = cy - (th + sh) / 2f;
            using (var fmt = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            {
                g.DrawStringAA(title, boldFont, white, new RectangleF(x, y, w, th), fmt);
                g.DrawStringAA(sub, nameFont, gray, new RectangleF(x, y + th, w, sh), fmt);
            }
        }
    }
}
