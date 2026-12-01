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
        static int onlineTopic, onlineNext, onlinePick = -1;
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
            Note("Goes online only when you press Browse, More or Select.");
            if (online.Count > 0)
            {
                var grid = new SetWallGrid();
                grid.Tag = "grid";
                foreach (var p in online) grid.Cells.Add(new SetWallGrid.Cell { Title = p.Title, Thumb = p.Thumb });
                grid.Selected = onlinePick;
                grid.Picked += i => { onlinePick = i; BeginInvoke((Action)RebuildWallpaper); };
                Add(grid);
                if (onlinePick >= 0 && onlinePick < online.Count) PickedPhoto(online[onlinePick]);
                if (onlineNext > 0) Link(NewCard(), "More", null, () => Fetch(false));
            }
            if (onlineStatus.Length > 0) Note(onlineStatus);
        }

        void PickedPhoto(WpOnline.Photo p)
        {
            var view = new SetWallPreview { Picture = p.Thumb, Tag = "grid" };
            Add(view);
            SetCard c = NewCard();
            Info(c, "Photographer", p.Author);
            Link(c, "Licence", p.Licence, () => SetUi.OpenTarget(p.LicenceUrl));
            Link(c, "Photo page", "commons.wikimedia.org", () => SetUi.OpenTarget(p.Page));
            Link(c, "Select: download and set as wallpaper", null, () => Online(() =>
            {
                if (!Wallpapers.UseOnline(WpOnline.Download(p))) throw new InvalidOperationException("Windows refused the wallpaper");
                onlineStatus = "Wallpaper set. Photo: " + p.Author + " (" + p.Licence + ").";
            }, "Downloading the 4K picture..."));
        }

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
                    if (fresh) { online.Clear(); onlinePick = -1; }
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
