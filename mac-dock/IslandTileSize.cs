// Tile size of the Smart Stack (Settings > Dynamic Island > General and size). A card is laid out for the default
// tile and drawn through one scale factor, so its layout, icons and labels grow or shrink together.
// Setting (dock.txt): island-tile-size = small | medium (default) | large.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace MacDock
{
    static partial class IslandCfg
    {
        public static float TileScale
        {
            get
            {
                string v = SetCfg.Get("island-tile-size");
                return v == "small" ? 0.85f : v == "large" ? 1.12f : 1f;
            }
        }
        public static int CardSlot(float ds) { return (int)(CardHeight * ds * TileScale); }
    }

    sealed partial class IslandForm
    {
        float tileK = 1;      // not 1 only while a scaled card is being drawn
        PointF tileAt;        // the corner it is scaled about

        Point ToCard(Point p)
        {
            if (tileK == 1 || p.X <= -1000) return p;
            return new Point((int)Math.Floor(tileAt.X + (p.X - tileAt.X) / tileK), (int)Math.Floor(tileAt.Y + (p.Y - tileAt.Y) / tileK));
        }

        RectangleF FromCard(RectangleF r, PointF o, float k)
        {
            return r.IsEmpty ? r : new RectangleF(o.X + (r.X - o.X) * k, o.Y + (r.Y - o.Y) * k, r.Width * k, r.Height * k);
        }
        Rectangle FromCard(Rectangle r, PointF o, float k) { return r.IsEmpty ? r : Rectangle.Round(FromCard((RectangleF)r, o, k)); }

        // Draws a stack card on its tile. The click areas the card records are moved to where they appear on screen.
        void DrawOnTile(IIslandCard card, IslandCardContext c, RectangleF tile, float nudge)
        {
            float k = IslandCfg.TileScale;
            int own = card.Height(Ds), height = (int)(tile.Height / k);
            var r = new RectangleF(tile.Left - 4 + nudge, tile.Top + Math.Max(0, (height - own) / 2), tile.Width / k + 8, own);
            if (k == 1) { card.Draw(c, r); return; }
            var o = tile.Location;
            int first = hits.Count;
            Rectangle thumb = thumbRect, scrub = scrubRect, bright = brightRect, volume = volumeRect;
            RectangleF rings = ringsBand, shots = shotsBand;
            Rectangle[] tools = (Rectangle[])toolRects.Clone(), thumbs = (Rectangle[])shotRects.Clone();
            var strips = stripRects.ToList();
            GraphicsState st = c.G.Save();
            tileK = k; tileAt = o;
            try
            {
                c.G.TranslateTransform(o.X, o.Y); c.G.ScaleTransform(k, k); c.G.TranslateTransform(-o.X, -o.Y);
                c.Cursor = ToCard(c.Cursor);
                card.Draw(c, r);
            }
            finally
            {
                tileK = 1;
                c.G.Restore(st);
                for (int i = first; i < hits.Count; i++) hits[i].Rect = FromCard(hits[i].Rect, o, k);
                if (thumbRect != thumb) thumbRect = FromCard(thumbRect, o, k);
                if (scrubRect != scrub) scrubRect = FromCard(scrubRect, o, k);
                if (brightRect != bright) brightRect = FromCard(brightRect, o, k);
                if (volumeRect != volume) volumeRect = FromCard(volumeRect, o, k);
                if (ringsBand != rings) ringsBand = FromCard(ringsBand, o, k);
                if (shotsBand != shots) shotsBand = FromCard(shotsBand, o, k);
                for (int i = 0; i < tools.Length; i++) if (toolRects[i] != tools[i]) toolRects[i] = FromCard(toolRects[i], o, k);
                for (int i = 0; i < thumbs.Length; i++) if (shotRects[i] != thumbs[i]) shotRects[i] = FromCard(shotRects[i], o, k);
                if (!stripRects.SequenceEqual(strips))
                    for (int i = 0; i < stripRects.Count; i++) stripRects[i] = new KeyValuePair<Rectangle, string>(FromCard(stripRects[i].Key, o, k), stripRects[i].Value);
            }
        }
    }
}
