// Now Playing between the large cover and the lyrics layout, from cached layers (see IslandMotion.cs).

using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace MacDock
{
    sealed partial class IslandForm
    {
        internal sealed partial class NowPlayingView
        {
            // The cover at full, half and quarter size, so GDI never shrinks it by much; and the card's black outside
            // each rounded corner.
            Surface[] covers;
            Bitmap coverOf;
            Surface[] corners;

            Surface[] CoverLayers(Bitmap art, int px)
            {
                if (covers != null && coverOf == art && covers[0].Width == px) return covers;
                if (covers != null) foreach (Surface old in covers) old.Dispose();
                covers = new Surface[3]; coverOf = art;
                for (int i = 0; i < 3; i++)
                {
                    int n = Math.Max(1, px >> i);
                    covers[i] = new Surface(n, n);
                    using (var g = covers[i].Begin())
                    {
                        float k = Math.Max((float)n / art.Width, (float)n / art.Height);
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.DrawImage(art, (n - art.Width * k) / 2, (n - art.Height * k) / 2, art.Width * k, art.Height * k);
                    }
                }
                return covers;
            }

            Surface[] CornerLayers()
            {
                if (corners != null) return corners;
                const int n = 24;
                corners = new Surface[4];
                for (int i = 0; i < 4; i++)
                {
                    corners[i] = new Surface(n, n);
                    using (var g = corners[i].Begin())
                    using (var path = new GraphicsPath(FillMode.Alternate))
                    using (var black = new SolidBrush(Color.Black))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        // The tile minus a quarter circle: top left, top right, bottom left, bottom right.
                        path.AddRectangle(new Rectangle(0, 0, n, n));
                        path.AddPie(i % 2 == 0 ? 0 : -n, i < 2 ? 0 : -n, 2 * n, 2 * n, i == 0 ? 180 : i == 1 ? 270 : i == 2 ? 90 : 0, 90);
                        g.FillPath(black, path);
                    }
                }
                return corners;
            }

            public override SheetMotion StartMotion(Graphics g, RectangleF p)
            {
                MediaInfo m = Feed.Media;
                if (m == null || m.Art == null || !morphPlaced) return null;
                Lyrics words = LyricsFeed.On ? LyricsFeed.For(m) : null;
                float w = p.Width - 56;
                bool has = words != null && words.Has && LayoutReady(g, words, w);
                double to = has ? 1 : 0;
                if (Math.Abs(morph.Value - to) <= 0.004) return null;
                if (has) { kept = words; keptFor = m.Title; }
                else if (kept == null || keptFor != m.Title || !LayoutReady(g, kept, w)) return null;
                return new LyricsMotion(this, g, p, m, to);
            }

            sealed class LyricsMotion : SheetMotion
            {
                readonly NowPlayingView v;
                readonly Surface[] cover, corner;
                readonly Surface list, wide, narrow, buttonOn, buttonOff;
                readonly Lyrics words;
                readonly string title;
                readonly float s, us, left, w, cx, top, big, small, titleTop, listTop, listHeight;
                Spring spring;
                double to;
                volatile bool on;
                double wanted;

                public LyricsMotion(NowPlayingView view, Graphics g, RectangleF p, MediaInfo m, double target)
                {
                    v = view;
                    IslandSheet sheet = v.S;
                    s = sheet.Ds; us = sheet.PixelScale;
                    left = p.Left + 28; w = p.Width - 56; cx = p.Left + p.Width / 2; top = p.Top;
                    titleTop = p.Bottom - 222 * s;
                    big = Math.Max(60 * s, Math.Min(w, titleTop - 10 * s - (p.Top + 4 * s))); small = 52 * s;
                    listTop = p.Top + 68 * s; listHeight = p.Bottom - 176 * s - listTop;
                    words = v.kept; title = m.Title; spring = v.morph; to = wanted = target; on = LyricsFeed.On;

                    // The list at full strength (drawn into the view's cache; alpha 0 leaves the card alone).
                    v.DrawLines(g, new RectangleF(left, listTop, w, listHeight), words, 0, false, true, 1);
                    list = v.listBmp;
                    cover = v.CoverLayers(m.Art, (int)Math.Ceiling(big * us));
                    corner = v.CornerLayers();

                    float narrowW = left + w - (left + small + 12 * s);
                    wide = sheet.Layer(w - 40 * s + 4 * s, 46 * s, lg => v.TitleText(lg, m, 2 * s, 0, w - 40 * s, 255));
                    narrow = sheet.Layer(narrowW - 40 * s + 4 * s, 46 * s, lg => v.TitleText(lg, m, 2 * s, 0, narrowW - 40 * s, 255));
                    bool was = on;
                    buttonOn = sheet.Layer(34 * s, 34 * s, lg => v.ButtonFace(lg, 17 * s, 17 * s, 255, true, false));
                    buttonOff = sheet.Layer(34 * s, 34 * s, lg => v.ButtonFace(lg, 17 * s, 17 * s, 255, false, false));

                    Dirty = Rectangle.FromLTRB((int)Math.Floor((left - 8 * s) * us), (int)Math.Floor(top * us),
                        (int)Math.Ceiling((left + w + 8 * s) * us), (int)Math.Ceiling((p.Bottom - 174 * s) * us));
                }

                static float Clamp(double k) { return (float)Math.Max(0, Math.Min(1, k)); }

                public override void Retarget()
                {
                    on = LyricsFeed.On;
                    MediaInfo m = Feed.Media;
                    wanted = on && m != null && m.Title == title ? 1 : 0;
                }

                public override void AddHits()
                {
                    float k = (float)wanted;
                    float x = Mix(left, left + small + 12 * s, k), y = Mix(titleTop, top + 9 * s, k), wd = Mix(w, left + w - (left + small + 12 * s), k);
                    var r = new RectangleF(x + wd - 32 * s, y + 6 * s, 32 * s, 32 * s);
                    IslandSheet sheet = v.S;
                    sheet.AddHit(Rectangle.Round(r), () => { SetCfg.SetBool(LyricsFeed.Key, !LyricsFeed.On); sheet.Changed(); });
                }

                public override bool Frame(Surface target, double dt)
                {
                    to = System.Threading.Volatile.Read(ref wanted);
                    spring.Step(to, IslandTheme.PageSpring, 1.0, dt);
                    bool more = !spring.IsSettled(to, 0.004);
                    if (!more) spring.Snap(to);
                    float k = Clamp(spring.Value);
                    var all = new Rectangle(0, 0, target.Width, target.Height);

                    float size = Mix(big, small, k), bx = Mix(cx - big / 2, left, k), by = Mix(top + 4 * s, top + 6 * s, k);
                    float beside = left + small + 12 * s;
                    float x = Mix(left, beside, k), y = Mix(titleTop, top + 9 * s, k), wd = Mix(w, left + w - beside, k);

                    // The list stays below the title row and the cover, so neither ever crosses it.
                    int la = (int)(255 * Late(k));
                    if (la > 0)
                    {
                        float pop = 0.97f + 0.03f * k, midX = left + w / 2, midY = listTop + (1 - k) * 14 * s + listHeight / 2;
                        int clipTop = (int)Math.Ceiling(Math.Max(y + 46 * s, by + size) * us);
                        target.BlendScaled(list, Pixels(midX - w * pop / 2, midY - listHeight * pop / 2, w * pop, listHeight * pop),
                            Rectangle.FromLTRB(Dirty.Left, clipTop, Dirty.Right, Dirty.Bottom), (byte)la);
                    }

                    Rectangle box = Pixels(bx, by, size, size);
                    Surface art = box.Width <= cover[2].Width ? cover[2] : box.Width <= cover[1].Width ? cover[1] : cover[0];
                    target.BlendScaled(art, box, all, 255);
                    int rad = (int)Math.Round(Mix(18 * s, 12 * s, k) * us);
                    target.BlendScaled(corner[0], new Rectangle(box.Left, box.Top, rad, rad), all, 255);
                    target.BlendScaled(corner[1], new Rectangle(box.Right - rad, box.Top, rad, rad), all, 255);
                    target.BlendScaled(corner[2], new Rectangle(box.Left, box.Bottom - rad, rad, rad), all, 255);
                    target.BlendScaled(corner[3], new Rectangle(box.Right - rad, box.Bottom - rad, rad, rad), all, 255);

                    Surface text = k < 0.85f ? wide : narrow;
                    var at = new Rectangle((int)Math.Round((x - 2 * s) * us), (int)Math.Round(y * us), text.Width, text.Height);
                    int right = (int)Math.Ceiling((x + wd - 40 * s) * us) + 2;
                    target.BlendScaled(text, at, Rectangle.FromLTRB(at.Left, at.Top, Math.Min(at.Right, right), at.Bottom), 255);

                    Surface face = on ? buttonOn : buttonOff;
                    target.BlendScaled(face, new Rectangle((int)Math.Round((x + wd - 33 * s) * us), (int)Math.Round((y + 5 * s) * us), face.Width, face.Height), all, 255);
                    return more;
                }

                Rectangle Pixels(float x, float y, float width, float height)
                {
                    return new Rectangle((int)Math.Round(x * us), (int)Math.Round(y * us), (int)Math.Round(width * us), (int)Math.Round(height * us));
                }

                public override void Finish()
                {
                    v.morph = spring;
                    v.morphing = false;
                }

                public override void Dispose()
                {
                    wide.Dispose(); narrow.Dispose(); buttonOn.Dispose(); buttonOff.Dispose();
                }
            }
        }
    }
}
