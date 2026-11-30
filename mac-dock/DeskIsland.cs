// Island cards on the desktop, drawn by the Island's own code (RenderPinned, IslandPinned.cs): a change to a card
// shows in both places. The "Island Card" widget can show any card; some medium widgets are made of cards too.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;

namespace MacDock
{
    sealed partial class IslandForm
    {
        public const float DeskCardW = 420 - 2 * IslandTheme.CardInset;
        public static float DeskCardH { get { return (int)(IslandCfg.CardHeight * Ds); } }

        public static List<string> DeskCards()
        {
            IslandForm f = live;
            if (f == null || f.IsDisposed) return new List<string>();
            f.EnsureCards();
            return IslandStack.Registered().Select(c => c.Id).ToList();
        }

        // Card "id" into "to" (the widget's own units); its click areas are added to "into".
        public static void DeskCard(Graphics g, string id, RectangleF to, List<KeyValuePair<RectangleF, Action>> into)
        {
            IslandForm f = live;
            if (f == null || f.IsDisposed) return;
            float fit = Math.Min(to.Width / DeskCardW, to.Height / DeskCardH);
            float w = DeskCardW * fit, h = DeskCardH * fit, x = to.X + (to.Width - w) / 2, y = to.Y + (to.Height - h) / 2;
            float device = Math.Max(0.5f, g.Transform.Elements[0]), k = fit * device;
            var own = new List<Hit>();
            using (var b = new Bitmap(Math.Max(1, (int)Math.Ceiling(DeskCardW * k) + 8), Math.Max(1, (int)Math.Ceiling(DeskCardH * k) + 2), System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
            {
                using (Graphics c = Graphics.FromImage(IslandCfg.TextDpi(b)))
                {
                    c.ScaleTransform(k, k);
                    c.SmoothingMode = SmoothingMode.AntiAlias; Typography.Prepare(c);
                    c.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    c.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    f.RenderPinned(c, id, new RectangleF(4 / k, 0, DeskCardW, DeskCardH), new Point(-1000, -1000), own);
                }
                GraphicsState state = g.Save();
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(b, new RectangleF(x - 4 / device, y, b.Width / device, b.Height / device));
                g.Restore(state);
            }
            foreach (Hit hit in own)
            {
                Action click = hit.Click;
                if (click == null) continue;
                into.Add(new KeyValuePair<RectangleF, Action>(new RectangleF(x + hit.Rect.X * fit, y + hit.Rect.Y * fit, hit.Rect.Width * fit, hit.Rect.Height * fit), click));
            }
        }
    }

    static partial class DeskArt
    {
        // "Island look" (the default) is about the large view: widgets with an Island view open it.
        public static bool IslandLook { get { return SetCfg.GetBool("desktop-widget-island-look", true); } }

        // Only the Island Card widget is drawn from the Island's cards: its tile fits one card at a readable size.
        static string[] CardsFor(DeskItem i)
        {
            return i.Type == "islandcard" ? new[] { string.IsNullOrEmpty(i.Data) ? "month" : i.Data } : null;
        }

        // The month card is small inside a tile: a medium Island Card showing it is drawn as the full-size calendar.
        static bool AsCalendar(DeskItem i) { return i.Type == "islandcard" && i.Size == 1 && (CardsFor(i)[0] == "month" || CardsFor(i)[0] == "calendar");
        }

        static bool IslandDrawn(Graphics g, DeskItem i, RectangleF r, List<KeyValuePair<RectangleF, Action>> hits)
        {
            if (AsCalendar(i)) { Month(g, r, 1); return true; }
            string[] ids = CardsFor(i);
            List<string> have = ids == null ? null : IslandForm.DeskCards();
            if (ids == null || have.Count == 0) return false;
            ids = ids.Where(have.Contains).ToArray();
            if (ids.Length == 0) return false;
            float h = (r.Height - 8) / ids.Length;
            for (int k = 0; k < ids.Length; k++)
                IslandForm.DeskCard(g, ids[k], new RectangleF(4, 4 + k * h, r.Width - 8, h), hits);
            return true;
        }

        static string CardName(string id)
        {
            return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(id.Replace('-', ' ').Replace("moonphase", "moon phase").Replace("yearprogress", "year progress").Replace("worldclock", "world clock").Replace("shotstrip", "shot strip")
                .Replace("screentime", "screen time").Replace("recentfiles", "recent files").Replace("recentplayed", "recently played").Replace("liveactivity", "live activity").Replace("multitimer", "timers"));
        }

        static void IslandView(Graphics g, DeskItem i, List<KeyValuePair<RectangleF, Action>> hits)
        {
            string now = CardsFor(i)[0];
            IslandForm.DeskCard(g, now, new RectangleF(24, 54, 472, 120), hits);
            T(g, "Choose a card", 12, true, Dim, 28, 182, 300, 18);
            List<string> all = IslandForm.DeskCards();
            for (int k = 0; k < Math.Min(40, all.Count); k++)
            {
                string id = all[k];
                Segment(g, hits, new RectangleF(24 + (k % 4) * 119, 204 + (k / 4) * 34, 113, 29), CardName(id), id == now, () => { i.Data = id; DeskWidgets.Save(); }, 11);
            }
        }
    }
}
