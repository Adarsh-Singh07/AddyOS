// "Now Playing on top": the media card pinned above the Smart Stack rows while a player has something, instead of
// being a card inside them. A tap on it opens the expanded Now Playing. The panel's springs animate its coming and
// going; the six-second track-change hold (IslandMediaHold) keeps it through skips.
// Setting (dock.txt): island-np-strip, on by default.

using System.Drawing;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class IslandForm
    {
        static bool NowStripOn { get { return IslandStack.On && SetCfg.GetBool("island-np-strip", true) && MediaCardOn; } }
        internal static bool NowPlayingOnTop { get { return NowStripOn; } }
        static bool NowStripShown { get { return NowStripOn && Feed.Media != null; } }
        int StripPad { get { return (int)(5 * Ds); } } // extra room above and below the strip's controls
        int NowStripHeight { get { return NowStripShown ? MediaCardH - 8 + 2 * StripPad + IslandTheme.CardInset : 0; } }

        // Drawn after the rows, so its progress bar is the one that can be dragged.
        void DrawNowStrip(Graphics g, RectangleF pill, float y, Brush white, Brush gray, int alpha)
        {
            if (!NowStripShown) return;
            var card = new RectangleF(pill.Left + IslandTheme.CardInset, pill.Top + y, pill.Width - 2 * IslandTheme.CardInset, MediaCardH - 8 + 2 * StripPad);
            DrawTile(g, card, alpha); // the same surface and corners as the cards below
            inTile = true;
            using (var left = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                DrawMediaCard(g, pill, y + StripPad - 2, white, gray, left, alpha);
            inTile = false;
            // buttons were added first and win; the rest of the card opens the full view
            hits.Add(new Hit { Rect = Rectangle.Round(card), Click = () => ExpandCard("media"), Expands = "media" });
        }
    }
}
