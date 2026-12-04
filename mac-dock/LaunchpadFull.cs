// The "Full screen" Launchpad style (macOS Lion to Sonoma): the whole screen blurred, a search field at the top, pages of
// large icons with page dots, sideways swiping, folders as a rounded panel and a jiggle mode. Data, search, folders, order,
// menus and drag and drop are the ones the other two styles use (MissionControl.cs).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class MissionControl
    {
        public static string StyleName { get { string s = SetCfg.Get("launchpad-style"); return s == "classic" || s == "fullscreen" ? s : "panel"; } }

        readonly string styleAtBirth = StyleName;
        readonly bool fullStyle = StyleName == "fullscreen";

        const int FullColumns = 7, FullRows = 5, FolderRows = 3;
        int fullCols = FullColumns, fullRows = FullRows, fullPages = 1, gridPage, rootPage;
        Rectangle fullCells;            // the first page's block of cells, in screen pixels

        // "MacDock.exe --test-profile <folder> --launchpad-shot <out>": renders the hidden window in a few states to PNGs.
        // The live blur is the compositor's and is not in them.
        public static int Shot(string outDir)
        {
            try
            {
                Typography.Configure(AppPaths.Config); Theme.Refresh(); Motion.Refresh(); Styles.Load();
                System.IO.Directory.CreateDirectory(outDir);
                AppDirectory.Build();
                using (var m = new MissionControl(Page.Apps, true))
                {
                    var report = new List<string>();
                    Action<string> save = name =>
                    {
                        m.lastStaticKey = int.MinValue; m.Render();
                        using (var b = new Bitmap(m.Width, m.Height))
                        {
                            using (Graphics g = Graphics.FromImage(b)) { g.Clear(Color.FromArgb(70, 90, 130)); g.DrawImageUnscaled(m.surface.Bitmap, 0, 0); }
                            b.Save(System.IO.Path.Combine(outDir, name + ".png"), ImageFormat.Png);
                        }
                        report.Add(name + ": tiles " + m.tiles.Count + ", pages " + m.fullPages + ", page " + m.gridPage + ", scroll " + m.scroll.Value);
                    };
                    for (int i = 0; i < 100; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(80); }
                    save("main");
                    if (m.fullStyle)
                    {
                        m.gridPage = 1; m.LayoutAll(); m.scrollGoal = m.goalSet = m.gridPage * m.Width; m.scroll.Snap(m.scrollGoal); save("page2");
                        m.gridPage = 0; m.scrollGoal = m.goalSet = 0; m.scroll.Snap(0);
                        m.SetJiggle(true); save("jiggle"); m.SetJiggle(false);
                        Tile folder = m.tiles.FirstOrDefault(t => t.Folder != null);
                        if (folder != null) { m.OpenFolderNow(folder.Folder); save("folder"); m.OpenFolderNow(null); }
                        m.search = "se"; m.RefreshSearch(); save("search");
                        m.search = ""; m.RefreshSearch(); m.LayoutAll();
                        // input paths, driven directly
                        m.wheelTick = 0; m.Wheel(-120, false, Point.Empty); report.Add("notch down -> page " + m.gridPage);
                        m.wheelTick = 0; m.Wheel(120, false, Point.Empty); report.Add("notch up -> page " + m.gridPage);
                        m.wheelTick = 0; for (int i = 0; i < 20; i++) m.Wheel(30, true, Point.Empty); report.Add("swipe right -> page " + m.gridPage);
                        m.wheelTick = 0; for (int i = 0; i < 20; i++) m.Wheel(30, true, Point.Empty); report.Add("second swipe right at the end -> page " + m.gridPage);
                        m.GoPage(0); m.selected = 0; m.MoveSelection(0, 1); m.MoveSelection(1, 0); report.Add("arrows down, right -> " + m.selected);
                        for (int i = 0; i < 6; i++) m.MoveSelection(0, 1); report.Add("arrows down past the page -> " + m.selected + ", page " + m.gridPage);
                        m.GoPage(1); if (folder != null) { m.GoPage(0); m.OpenFolderNow(folder.Folder); m.OpenFolderNow(null); report.Add("folder closed -> page " + m.gridPage + ", pages " + m.fullPages); }
                    }
                    System.IO.File.WriteAllLines(System.IO.Path.Combine(outDir, "report.txt"), report);
                }
                return 0;
            }
            catch (Exception ex) { System.IO.File.WriteAllText(System.IO.Path.Combine(outDir, "error.txt"), ex.ToString()); return 1; }
        }

        // ---------- layout ----------

        Rectangle FullSearchRect { get { int w = Px(240), h = Px(32); return new Rectangle((Width - w) / 2, BarClearance + Px(16), w, h); } }
        Rectangle FullSortRect { get { Rectangle f = FullSearchRect; return new Rectangle(f.Right + Px(10), f.Top, f.Height, f.Height); } }

        Rectangle FullContent
        {
            get
            {
                int top = FullSearchRect.Bottom + Px(openFolder != null ? 96 : 28);
                return new Rectangle(0, top, Width, Math.Max(200, Height - DockClearance - Px(36) - top));
            }
        }

        // The rounded panel an open folder's apps sit on.
        Rectangle FullFolderRect
        {
            get { return Rectangle.Inflate(fullCells, Px(30), Px(18)); }
        }

        void LayoutFullTiles()
        {
            Rectangle area = FullContent;
            pinBand = Rectangle.Empty;
            bool folder = openFolder != null;
            fullCols = FullColumns;
            fullRows = folder ? Math.Max(1, Math.Min(FolderRows, (tiles.Count + fullCols - 1) / fullCols)) : FullRows;
            columns = fullCols;
            int cw = Math.Min(Px(folder ? 132 : 168), (Width - Px(120)) / fullCols);
            int ch = Math.Min(Px(folder ? 140 : 156), area.Height / fullRows);
            int iconSize = Math.Max(32, Math.Min(Px(96), Math.Min(cw - Px(24), ch - Px(38))));
            int left = (Width - fullCols * cw) / 2;
            int top = area.Top + (folder ? Math.Max(0, (area.Height - fullRows * ch) / 3) : (area.Height - fullRows * ch) / 2);
            fullCells = new Rectangle(left, top, fullCols * cw, fullRows * ch);
            int per = fullCols * fullRows;
            fullPages = Math.Max(1, (tiles.Count + per - 1) / per);
            for (int i = 0; i < tiles.Count; i++)
            {
                Tile t = tiles[i];
                int page_ = i / per, k = i % per;
                t.Rect = new Rectangle(page_ * Width + left + (k % fullCols) * cw, top + (k / fullCols) * ch, cw, ch);
                t.IconRect = new Rectangle(t.Rect.Left + (cw - iconSize) / 2, t.Rect.Top + Px(6), iconSize, iconSize);
                t.AddRect = jiggling && t.Folder == null && !t.IsFile ? new Rectangle(t.IconRect.Left - Px(8), t.IconRect.Top - Px(8), Px(24), Px(24)) : Rectangle.Empty;
            }
            maxScroll = (fullPages - 1) * Width;
            gridPage = Math.Max(0, Math.Min(fullPages - 1, gridPage));
            if (scrollGoal > maxScroll || scrollGoal != gridPage * Width && scrollMode == Scrolls.Glide)
            {
                scrollGoal = goalSet = gridPage * Width;
                scroll.Snap(scrollGoal);
            }
        }

        // The grid moves sideways in this style and up and down in the others.
        void Shift(ref Rectangle r, int offset) { if (fullStyle) r.Offset(-offset, 0); else r.Offset(0, -offset); }

        // ---------- pages ----------

        void GoPage(int next)
        {
            gridPage = Math.Max(0, Math.Min(fullPages - 1, next));
            Glide(gridPage * Width, 15); // critically damped: no overshoot
            hover = -1; dirty = true; Kick();
        }

        bool fullSwiped;

        // One page per swipe or notch. A touchpad's first part follows the fingers; past the threshold the page commits.
        void FullWheel(int delta, bool horizontal)
        {
            int now = Environment.TickCount;
            if (unchecked(now - wheelTick) > GestureGapMs) { fullSwiped = false; wheelTouch = false; sumX = sumY = 0; }
            wheelTick = now;
            if (delta % 120 != 0) wheelTouch = true;
            if (horizontal) sumX += delta; else sumY -= delta;
            if (fullSwiped) return;
            double move = Math.Abs(sumX) >= Math.Abs(sumY) ? sumX : sumY;
            if (!wheelTouch) { if (Math.Abs(move) >= 120) { fullSwiped = true; GoPage(gridPage + Math.Sign(move)); } return; }
            int next = gridPage + Math.Sign(move);
            if (Math.Abs(move) >= SwipeUnits && next >= 0 && next < fullPages) { fullSwiped = true; GoPage(next); return; }
            scrollMode = Scrolls.Touch;
            scrollGoal = goalSet = Stretch(gridPage * Width + move);
            Kick();
        }

        bool MoveFullPan(Point at)
        {
            if (!panArmed) return false;
            if (!panning)
            {
                if (Math.Abs(at.X - panFrom) <= 8) return false;
                panning = true; dragTile = null; panFrom = at.X; StopPress();
                panStart = Unstretch(scroll.Value); panTrail.Clear();
                hover = -1; hoverAction = false;
            }
            double shown = Stretch(panStart - (at.X - panFrom));
            scrollMode = Scrolls.Drag;
            scroll.Snap(shown); scrollGoal = goalSet = shown;
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            panTrail.Add(new KeyValuePair<long, double>(now, at.X));
            while (panTrail.Count > 2 && now - panTrail[0].Key > System.Diagnostics.Stopwatch.Frequency / 10) panTrail.RemoveAt(0);
            dirty = true; Kick();
            return true;
        }

        void EndFullPan()
        {
            double speed = 0;
            long now = System.Diagnostics.Stopwatch.GetTimestamp(), f = System.Diagnostics.Stopwatch.Frequency;
            if (panTrail.Count > 1 && now - panTrail[panTrail.Count - 1].Key < f / 12)
            {
                var a = panTrail[0]; var b = panTrail[panTrail.Count - 1];
                double secs = (b.Key - a.Key) / (double)f;
                if (secs > 0.008) speed = -(b.Value - a.Value) / secs;
            }
            double moved = scroll.Value - gridPage * Width;
            int step = Math.Abs(speed) > 500 ? Math.Sign(speed) : Math.Abs(moved) > Width / 4 ? Math.Sign(moved) : 0;
            scroll.Velocity = 0; // a flick's speed would carry the page past its place
            GoPage(gridPage + step);
        }

        int edgeTick;

        // A tile held at the left or right edge turns the page.
        void FullDragEdge(Point p)
        {
            int dir = p.X < Px(60) ? -1 : p.X > Width - Px(60) ? 1 : 0;
            if (dir == 0) { edgeTick = 0; return; }
            int now = Environment.TickCount;
            if (edgeTick == 0) edgeTick = now;
            else if (unchecked(now - edgeTick) > 600) { edgeTick = now; GoPage(gridPage + dir); }
        }

        int DotAt(Point p)
        {
            for (int i = 0; fullPages > 1 && i < fullPages; i++) if (Rectangle.Inflate(DotRect(i), Px(5), Px(8)).Contains(p)) return i;
            return -1;
        }

        Rectangle DotRect(int i)
        {
            int d = Px(8), gap = Px(14), total = fullPages * d + (fullPages - 1) * gap;
            return new Rectangle((Width - total) / 2 + i * (d + gap), FullContent.Bottom + Px(14), d, d);
        }

        // A left click that hit no tile.
        void FullEmptyClick(Point p)
        {
            int dot = DotAt(p);
            if (dot >= 0) { GoPage(dot); return; }
            if (jiggling) { SetJiggle(false); return; }
            if (openFolder != null)
            {
                if (FolderNameRect.Contains(p)) { renaming = true; renameBuffer = openFolder; dirty = true; }
                else if (!FullFolderRect.Contains(p)) ShowFolder(null);
                return;
            }
            if (!FullSearchRect.Contains(p)) BeginClose();
        }

        // ---------- jiggle mode ----------

        bool jiggling;
        System.Windows.Forms.Timer holdTimer;
        FrameTimer jiggleTimer;

        void ArmPress()
        {
            if (jiggling || search.Length > 0) return;
            if (holdTimer == null)
            {
                holdTimer = new System.Windows.Forms.Timer { Interval = 600 };
                holdTimer.Tick += (s, e) =>
                {
                    holdTimer.Stop();
                    if (disposedFlag || closing || panning || dragSource != null || pressedTile == null || (MouseButtons & System.Windows.Forms.MouseButtons.Left) == 0) return;
                    swallowClick = true; panArmed = false; // the release that ends the hold is not a click; a drag still moves the icon
                    SetJiggle(true);
                };
                Disposed += (s, e) => { holdTimer.Dispose(); if (jiggleTimer != null) jiggleTimer.Dispose(); DropPages(); };
            }
            holdTimer.Stop(); holdTimer.Start();
        }

        void StopPress() { if (holdTimer != null) holdTimer.Stop(); }

        void SetJiggle(bool on)
        {
            if (jiggling == on) return;
            jiggling = on;
            if (jiggleTimer == null)
            {
                jiggleTimer = new FrameTimer(this);
                jiggleTimer.Tick += (s, e) => { if (disposedFlag || closing || !jiggling) { jiggleTimer.Stop(); return; } if (!InTransition) { dirty = true; Kick(); } };
            }
            if (on && !Motion.Reduced) jiggleTimer.Start(); else jiggleTimer.Stop();
            LayoutAll(); dirty = true; Kick();
        }

        // ---------- drawing ----------

        readonly Dictionary<int, KeyValuePair<int, Bitmap>> pageArt = new Dictionary<int, KeyValuePair<int, Bitmap>>();
        Font fullFont;

        void DropPages()
        {
            foreach (KeyValuePair<int, Bitmap> p in pageArt.Values) p.Value.Dispose();
            pageArt.Clear();
        }

        int PageStamp(int index, int per)
        {
            unchecked
            {
                int stamp = Width * 31 + fullCells.GetHashCode() + per;
                for (int i = index * per; i < Math.Min(tiles.Count, (index + 1) * per); i++)
                {
                    Tile t = tiles[i];
                    if (t.Folder == null && t.Icon == null) CachedIcon(t);
                    stamp = stamp * 31 + t.Label.GetHashCode() + (t.Icon != null ? 1 : 0) + (t.Target != null ? t.Target.GetHashCode() : 0);
                    if (t.Folder == null) continue;
                    foreach (Tile m in t.Members)
                    {
                        if (m.Icon == null) lock (tileIconCache) tileIconCache.TryGetValue(m.Target, out m.Icon);
                        stamp = stamp * 31 + (m.Icon != null ? 1 : 0);
                    }
                }
                return stamp;
            }
        }

        Bitmap PageArt(int index)
        {
            int per = fullCols * fullRows, stamp = PageStamp(index, per);
            KeyValuePair<int, Bitmap> have;
            if (pageArt.TryGetValue(index, out have))
            {
                if (have.Key == stamp) return have.Value;
                have.Value.Dispose(); pageArt.Remove(index);
            }
            var art = new Bitmap(fullCells.Width, fullCells.Height, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(art))
            {
                PrepareTiles(g);
                g.TranslateTransform(-(index * Width + fullCells.Left), -fullCells.Top);
                for (int i = index * per; i < Math.Min(tiles.Count, (index + 1) * per); i++) PaintFullTile(g, tiles[i], tiles[i].Rect, tiles[i].IconRect, 1, 0);
            }
            pageArt[index] = new KeyValuePair<int, Bitmap>(stamp, art);
            return art;
        }

        static void PrepareTiles(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            Typography.Prepare(g);
        }

        void PaintFullTile(Graphics g, Tile t, Rectangle cell, Rectangle icon, float scale, float angle)
        {
            GraphicsState st = g.Save();
            float cx = icon.Left + icon.Width / 2f, cy = icon.Top + icon.Height / 2f;
            if (scale != 1 || angle != 0) { g.TranslateTransform(cx, cy); g.RotateTransform(angle); g.ScaleTransform(scale, scale); g.TranslateTransform(-cx, -cy); }
            if (t.Folder != null) DrawFolderIcon(g, t, icon);
            else if (t.Icon != null) g.DrawImage(IconGlass.Of(t.Icon), icon);
            else using (GraphicsPath p = Layered.RoundedRect(icon, icon.Width * 0.22f))
                using (var fill = new SolidBrush(Color.FromArgb(22, 255, 255, 255))) g.FillPath(fill, p);
            g.Restore(st);

            if (fullFont == null) fullFont = PixelFont(13.5f * S, Weight.Medium);
            string name = Typography.Safe(t.Label);
            Font font = Typography.FontFor(fullFont, name);
            var box = new Rectangle(cell.Left + 4, icon.Bottom + Px(8), cell.Width - 8, Px(22));
            using (StringFormat f = Typography.Format(StringAlignment.Center))
            using (var shade = new SolidBrush(Color.FromArgb(110, 0, 0, 0)))
            using (var white = new SolidBrush(Color.White))
            {
                f.FormatFlags |= StringFormatFlags.NoWrap;
                f.Trimming = StringTrimming.EllipsisCharacter;
                g.DrawStringAA(name, font, shade, new Rectangle(box.X, box.Y + 1, box.Width, box.Height), f);
                g.DrawStringAA(name, font, white, box, f);
            }
        }

        Color FullTint { get { return Color.FromArgb(deskBlur != null || LiveBlur.On ? 105 : 245, 22, 22, 28); } }

        void FillFullBack(Graphics g, Rectangle r)
        {
            GraphicsState st = g.Save();
            g.SetClip(r);
            g.SmoothingMode = SmoothingMode.None; // an anti-aliased copy would leave a hairline round the band
            g.CompositingMode = CompositingMode.SourceCopy;
            if (deskBlur != null)
            {
                g.DrawImageUnscaled(deskBlur, 0, 0);
                g.CompositingMode = CompositingMode.SourceOver;
            }
            using (var tint = new SolidBrush(FullTint)) g.FillRectangle(tint, r);
            g.Restore(st);
        }

        void RenderFull()
        {
            int key;
            unchecked
            {
                key = (search.GetHashCode() * 31 + (renaming ? renameBuffer.GetHashCode() | 1 : 0)) * 31 + (openFolder != null ? openFolder.GetHashCode() : 0);
                key = key * 31 + Width + Height + (tiles.Count == 0 ? 1 : 0) + LaunchpadOrder.Mode.GetHashCode();
            }
            Rectangle screen = new Rectangle(0, 0, surface.Width, surface.Height);
            Rectangle band = Rectangle.Intersect(screen, Rectangle.FromLTRB(0, FullContent.Top - Px(18), Width, FullContent.Bottom + Px(34)));
            bool partial = !closing && key == lastStaticKey;
            lastStaticKey = key;
            if (partial)
            {
                using (Graphics g = Graphics.FromImage(surface.Bitmap)) { g.SetClip(band); DrawFullGrid(g, band); }
                PresentFrame(band);
                return;
            }
            using (Graphics g = surface.Begin())
            {
                FillFullBack(g, screen);
                DrawFullHeader(g);
                g.SetClip(band);
                DrawFullGrid(g, band);
            }
            LiveBlur.Set(this, new GlassShape(new RectangleF(0, 0, Width, Height), 0));
            LiveBlur.Pin(this, Home);
            stale = true;
            PresentFrame(Rectangle.Empty);
        }

        void DrawFullGrid(Graphics g, Rectangle band)
        {
            FillFullBack(g, band);
            PrepareTiles(g);
            int offset = (int)Math.Round(scroll.Value), per = fullCols * fullRows;
            if (openFolder != null)
                using (GraphicsPath p = Layered.RoundedRect(FullFolderRect, Px(34)))
                using (var fill = new SolidBrush(Color.FromArgb(dropKind == DropKind.Remove ? 24 : 46, 255, 255, 255)))
                {
                    g.FillPath(fill, p);
                    GlassRim.Around(g, FullFolderRect, Px(34));
                    g.SetClip(p, CombineMode.Intersect); // pages of a folder slide inside its panel
                }

            // The tiles that move on their own are drawn live over a hole in their page.
            var live = new List<int>();
            for (int i = 0; i < tiles.Count; i++)
                if (jiggling || i == hover || i == selected || tiles[i] == pressedTile) live.Add(i);

            for (int n = 0; n < fullPages && tiles.Count > 0; n++)
            {
                int x = n * Width + fullCells.Left - offset;
                if (x >= Width || x + fullCells.Width <= 0) continue;
                GraphicsState st = g.Save();
                foreach (int i in live)
                    if (i / per == n) { Rectangle hole = tiles[i].Rect; Shift(ref hole, offset); g.ExcludeClip(hole); }
                g.DrawImageUnscaled(PageArt(n), x, fullCells.Top);
                g.Restore(st);
            }
            foreach (int far in pageArt.Keys.Where(k => Math.Abs(k - gridPage) > 1 || k >= fullPages).ToList()) { pageArt[far].Value.Dispose(); pageArt.Remove(far); }

            double time = Environment.TickCount / 1000.0;
            foreach (int i in live)
            {
                Tile t = tiles[i];
                Rectangle cell = t.Rect, icon = t.IconRect;
                Shift(ref cell, offset); Shift(ref icon, offset);
                if (cell.Right < 0 || cell.Left > Width) continue;
                Lift lift;
                float scale = lifts.TryGetValue(t, out lift) ? LiftScale(lift, icon) : (!HoverMotion && (i == hover || i == selected) ? 1.04f : 1f);
                float angle = jiggling && !Motion.Reduced ? (float)(1.6 * Math.Sin(time * 22 + i * 1.9)) : 0;
                if (i == selected)
                    using (GraphicsPath p = Layered.RoundedRect(Rectangle.Inflate(icon, Px(9), Px(9)), Px(24)))
                    using (var fill = new SolidBrush(Color.FromArgb(34, 255, 255, 255)))
                        g.FillPath(fill, p);
                PaintFullTile(g, t, cell, icon, scale, angle);
                if (!t.AddRect.IsEmpty) { Rectangle x = t.AddRect; Shift(ref x, offset); DrawRoundButton(g, x, Color.FromArgb(215, 90, 90, 96), "x", hoverAction && i == hover); }
            }
            DrawDragOverlay(g, offset);
            g.ResetClip();
            g.SetClip(band);

            for (int i = 0; fullPages > 1 && i < fullPages; i++)
                using (var dot = new SolidBrush(Color.FromArgb(i == (int)Math.Round(scroll.Value / Width) ? 245 : 90, 255, 255, 255)))
                    g.FillEllipse(dot, DotRect(i));

            if (tiles.Count == 0)
            {
                string message = Typography.Safe(allTiles.Count == 0 ? "Loading apps..." : "No apps match \"" + search + "\"");
                using (var b = new SolidBrush(Color.FromArgb(190, 255, 255, 255)))
                    g.DrawStringAA(message, Typography.FontFor(searchFont, message), b, new Rectangle(0, FullContent.Top + Px(60), Width, Px(30)), Typography.Format(StringAlignment.Center));
            }
        }

        void DrawFullHeader(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Typography.Prepare(g);
            if (openFolder != null)
            {
                Rectangle name = FolderNameRect;
                if (renaming)
                    using (GraphicsPath p = Layered.RoundedRect(name, Px(9)))
                    using (var fill = new SolidBrush(Color.FromArgb(50, 255, 255, 255))) g.FillPath(fill, p);
                string title = Typography.Safe(renaming ? renameBuffer + "|" : openFolder);
                using (var b = new SolidBrush(Color.White))
                    g.DrawStringAA(title, Typography.FontFor(pillFont, title), b, name, Typography.Format(StringAlignment.Center));
                caretRect = Rectangle.Empty;
                return;
            }

            Rectangle box = FullSearchRect;
            using (GraphicsPath p = Layered.RoundedRect(box, Px(8)))
            using (var fill = new SolidBrush(Color.FromArgb(46, 255, 255, 255)))
            using (var rim = new Pen(Color.FromArgb(70, 255, 255, 255)))
            {
                g.FillPath(fill, p);
                g.DrawPath(rim, p);
            }
            bool empty = search.Length == 0;
            string shown = empty ? "Search" : Typography.Safe(search);
            Font font = Typography.FontFor(searchFont, shown);
            float textW = g.MeasureString(shown, font, 900, StringFormat.GenericTypographic).Width;
            float glass = Px(12), gap = Px(7);
            float x = empty ? box.Left + (box.Width - glass - gap - textW) / 2f : box.Left + Px(10);
            float cy = box.Top + box.Height / 2f;
            using (var ink = new Pen(Color.FromArgb(180, 255, 255, 255), Math.Max(1.4f, Px(16) / 10f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                // magnifyingglass
                float d = glass * 0.7f;
                g.DrawEllipse(ink, x, cy - glass / 2f, d, d);
                g.DrawLine(ink, x + d * 0.86f, cy - glass / 2f + d * 0.86f, x + glass, cy + glass / 2f);
            }
            using (var text = new SolidBrush(empty ? Color.FromArgb(170, 255, 255, 255) : Color.White))
            using (StringFormat f = Typography.Format())
            {
                f.FormatFlags |= StringFormatFlags.NoWrap;
                g.DrawStringAA(shown, font, text, new RectangleF(x + glass + gap, box.Top, box.Right - x - glass - gap - Px(6), box.Height), f);
            }
            float caret = x + glass + gap + (empty ? -Px(2) : Math.Min(textW + 2, box.Right - x - glass - gap - Px(6)));
            caretBox = box; caretCx = caret;
            caretRect = Rectangle.Intersect(new Rectangle((int)caret - 6, box.Top, 12, box.Height), new Rectangle(0, 0, surface.Width, surface.Height));
            try { if (caretPatch != null) caretPatch.Dispose(); caretPatch = surface.Bitmap.Clone(caretRect, PixelFormat.Format32bppPArgb); } catch { caretPatch = null; }
            DrawCaretMark(g, caretBox, caretCx);

            // ellipsis.circle: the sort menu
            Rectangle more = FullSortRect;
            using (var ink = new Pen(Color.FromArgb(190, 255, 255, 255), 1.5f))
            using (var dot = new SolidBrush(Color.FromArgb(210, 255, 255, 255)))
            {
                Rectangle ring = Rectangle.Inflate(more, -Px(6), -Px(6));
                g.DrawEllipse(ink, ring);
                float r = ring.Width / 14f, mx = ring.Left + ring.Width / 2f, my = ring.Top + ring.Height / 2f;
                for (int i = -1; i <= 1; i++) g.FillEllipse(dot, mx + i * ring.Width * 0.24f - r, my - r, r * 2, r * 2);
            }
        }
    }
}
