// Settings > Wallpaper > Online gallery (WpOnline.cs). Off until switched on; it only goes online on a button press.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MacDock
{
    // The picked photograph, large.
    sealed class SetWallPreview : Control, IFlowGrid
    {
        public Bitmap Picture;

        public SetWallPreview()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
        }

        Size Fit(int width)
        {
            int w = Math.Min(520, width - 8);
            return new Size(w, Picture == null ? 0 : w * Picture.Height / Math.Max(1, Picture.Width));
        }

        public int HeightFor(int width) { return Fit(width).Height + 8; }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Picture == null) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            Size s = Fit(Width);
            var r = new Rectangle((Width - s.Width) / 2, 4, s.Width, s.Height);
            using (var path = SetUi.Round(new RectangleF(r.X, r.Y, r.Width, r.Height), 12))
            {
                var old = g.Clip;
                g.SetClip(path, CombineMode.Intersect);
                g.DrawImage(Picture, r);
                g.Clip = old;
                using (var p = new Pen(SetUi.CardLine, 1f)) g.DrawPath(p, path);
            }
        }
    }

    sealed partial class SettingsForm
    {
        // Kept for the life of the dock, so reopening the page doesn't fetch again.
        static readonly List<WpOnline.Photo> online = new List<WpOnline.Photo>();
        static int onlineTopic, onlineNext;
        static WpOnline.Photo onlineGetting;
        static bool onlineBusy;
        static string onlineStatus = "";

        void RebuildWallpaper() { if (current.StartsWith("wallpaper")) BuildPage(current); }

        void OnlineSection()
        {
            Head("Online gallery");
            SetCard c = NewCard();
            Toggle(c, "Online gallery (Wikimedia Commons)", WpOnline.Wanted, v => { SetCfg.SetBool("wallpaper-online", v); BeginInvoke((Action)RebuildWallpaper); });
            if (!WpOnline.Wanted) { Note("Photos from Wikimedia Commons. Off: never contacted."); return; }
            PickerRow(c, "Show", WpOnline.Topics, onlineTopic, i => { onlineTopic = i; return true; }, "");
            Link(c, "Browse", null, () => Fetch(true));
            Note("Goes online only when you press Browse, More or a picture.");
            if (online.Count > 0)
            {
                var grid = new SetWallGrid();
                grid.Tag = "grid";
                foreach (var p in online) grid.Cells.Add(new SetWallGrid.Cell { Title = p.Title, Thumb = p.Thumb, Badge = p == onlineGetting ? WallBadge.Waiting : WallpaperSaved(p) ? WallBadge.None : WallBadge.Get });
                grid.Selected = Wallpapers.On ? online.FindIndex(p => WallpaperSaved(p) && Wallpapers.UsingOnline(WpOnline.PathFor(p))) : -1;
                grid.Asked += (n, at) => { if (WallpaperSaved(online[n])) OnlineMenu(at, WpOnline.PathFor(online[n])); };
                // one click: a saved picture is applied; otherwise it is downloaded
                grid.Picked += i => BeginInvoke((Action)(() =>
                {
                    var p = online[i];
                    string credit = "Photo: " + p.Author + " (" + p.Licence + ").";
                    if (WallpaperSaved(p)) { onlineStatus = credit; ApplyWallpaper(() => Wallpapers.UseOnline(WpOnline.PathFor(p))); RebuildWallpaper(); return; }
                    if (onlineBusy) return;
                    onlineGetting = p;
                    Online(() => { try { WpOnline.Download(p); onlineStatus = credit; } finally { onlineGetting = null; } }, "Downloading the 4K picture...");
                }));
                Add(grid);
                if (onlineNext > 0) Link(NewCard(), "More", null, () => Fetch(false));
            }
            if (onlineStatus.Length > 0) Note(onlineStatus);
        }

        static bool WallpaperSaved(WpOnline.Photo p) { return System.IO.File.Exists(WpOnline.PathFor(p)); }

        void Fetch(bool fresh)
        {
            int topic = onlineTopic, from = fresh ? 0 : onlineNext;
            Online(() =>
            {
                int next;
                var found = WpOnline.Search(topic, from, out next);
                foreach (var p in found)
                {
                    try { WpOnline.LoadThumb(p); } catch (Exception ex) { Program.Log(ex); }
                }
                OnUi(() =>
                {
                    if (fresh) online.Clear();
                    online.AddRange(found);
                    onlineNext = next;
                    onlineStatus = online.Count == 0 ? "No pictures found." : "";
                    RebuildWallpaper();
                });
            }, "Loading pictures...");
        }

        // One network job at a time, off the UI thread.
        void Online(Action job, string busy)
        {
            if (onlineBusy) return;
            onlineBusy = true;
            onlineStatus = busy;
            RebuildWallpaper();
            System.Threading.Tasks.Task.Run(() =>
            {
                try { job(); if (onlineStatus == busy) onlineStatus = ""; }
                catch (Exception ex) { Program.Log(ex); onlineStatus = "Couldn't reach the gallery or save the picture. Check the connection and try again."; }
                onlineBusy = false;
                OnUi(RebuildWallpaper);
            });
        }
    }
}
