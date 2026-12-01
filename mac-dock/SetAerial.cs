// Settings > Wallpaper > Aerial video wallpapers (Aerial.cs). Off until switched on.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class SettingsForm
    {
        static int aerialCategory, aerialTime, aerialShown = 12;
        static Aerial.Clip aerialPick;
        System.Windows.Forms.Timer aerialTick;
        SetRow aerialProgress;

        void AerialSection()
        {
            Head("Aerial video wallpapers");
            SetCard c = NewCard();
            Toggle(c, "Aerial", Aerial.Wanted, v =>
            {
                SetCfg.SetBool("wallpaper-aerial", v);
                if (!v) { Aerial.PauseAll(); ApplyWallpaper(() => !Wallpapers.On || !Wallpapers.IsAerial || Wallpapers.Disable()); }
                else BeginInvoke((Action)RebuildWallpaper);
            });
            if (!Aerial.Wanted) { Note("Apple's aerial videos. Off: nothing is contacted."); return; }
            WatchAerial();
            PickerRow(c, "Category", Aerial.Categories, aerialCategory, i => { aerialCategory = i; aerialShown = 12; OnUi(RebuildWallpaper); return true; }, "");
            PickerRow(c, "Time of day", Aerial.Times, aerialTime, i => { aerialTime = i; aerialShown = 12; OnUi(RebuildWallpaper); return true; }, "");
            string[] caps = Array.ConvertAll(Aerial.CapsGb, g => g + " GB");
            PickerRow(c, "Storage limit", caps, Math.Max(0, Array.IndexOf(Aerial.CapsGb, Aerial.CapGb)), i => { SetCfg.Set("wallpaper-aerial-cap", Aerial.CapsGb[i].ToString(), false); OnUi(RebuildWallpaper); return true; }, "");
            Info(c, "Storage used", Size(Aerial.Used));

            // downloaded clips first, so they are never hidden behind "More"
            var list = Aerial.All.Where(a => (aerialCategory == 0 || a.Category == Aerial.Categories[aerialCategory]) && (aerialTime == 0 || a.Time == Aerial.Times[aerialTime]))
                .OrderByDescending(a => a.Now == Aerial.State.Ready).ToList();
            Note(list.Count + " of " + Aerial.All.Count + " clips, mostly 150 to 700 MB, sent over plain HTTP.");
            var shown = list.GetRange(0, Math.Min(aerialShown, list.Count));
            var grid = new SetWallGrid();
            grid.Tag = "grid";
            foreach (Aerial.Clip a in shown) grid.Cells.Add(new SetWallGrid.Cell { Title = (a.Now == Aerial.State.Ready ? "✓ " : "") + a.Name, Thumb = AerialThumb(a) });
            grid.Selected = shown.IndexOf(aerialPick);
            grid.Asked += (n, at) => ClipMenu(at, shown[n]);
            grid.Picked += i => { aerialPick = shown[i]; BeginInvoke((Action)RebuildWallpaper); };
            Add(grid);
            aerialProgress = null;
            if (aerialPick != null && shown.Contains(aerialPick)) PickedClip(aerialPick);
            if (list.Count > shown.Count) Link(NewCard(), "More", (list.Count - shown.Count) + " left", () => { aerialShown += 12; RebuildWallpaper(); });
        }

        void PickedClip(Aerial.Clip a)
        {
            SetCard c = NewCard();
            aerialProgress = Info(c, a.Name + "  (" + a.Category + ", " + a.Time + ")", Progress(a));
            switch (a.Now)
            {
                case Aerial.State.Ready:
                    Link(c, "Use as video wallpaper", null, () => ApplyWallpaper(() => Wallpapers.UseAerial(a)));
                    break;
                case Aerial.State.Queued:
                case Aerial.State.Downloading:
                    Link(c, "Pause", null, () => Aerial.Pause(a));
                    break;
                default:
                    Link(c, a.Done > 0 ? "Resume download" : "Download", null, () => Aerial.Start(a));
                    break;
            }
            if (a.Now != Aerial.State.None) Link(c, "Delete", null, () =>
            {
                ApplyWallpaper(() => { bool ok = !(Wallpapers.On && Wallpapers.UsingFile(Aerial.PathOf(a))) || Wallpapers.Disable(); Aerial.Delete(a); return ok; });
            });
            if (a.Error != null) Note(a.Error);
        }

        static string Size(long bytes) { return bytes < 1073741824L ? (bytes / 1048576) + " MB" : (bytes / 1073741824.0).ToString("0.0") + " GB"; }

        static string Progress(Aerial.Clip a)
        {
            if (a.Now == Aerial.State.Ready) return "Downloaded";
            if (a.Now == Aerial.State.Queued) return "Waiting";
            if (a.Now == Aerial.State.None) return "Not downloaded";
            string at = a.Total > 0 ? (a.Done * 100 / a.Total) + "% of " + Size(a.Total) : Size(a.Done);
            return (a.Now == Aerial.State.Downloading ? "Downloading " : a.Now == Aerial.State.Paused ? "Paused " : "Stopped ") + at;
        }

        // Live progress and a rebuild when a clip changes state, only while this page exists.
        void WatchAerial()
        {
            if (aerialTick != null) return;
            Action changed = () => OnUi(RebuildWallpaper);
            Aerial.Changed += changed;
            aerialTick = new System.Windows.Forms.Timer { Interval = 1000 };
            aerialTick.Tick += (s, e) =>
            {
                if (current != "wallpaper-aerial" || aerialProgress == null || aerialProgress.IsDisposed || aerialPick == null) return;
                string v = Progress(aerialPick);
                if (aerialProgress.Value != v) { aerialProgress.Value = v; aerialProgress.Invalidate(); }
            };
            aerialTick.Start();
            Disposed += (s, e) => { Aerial.Changed -= changed; aerialTick.Dispose(); };
        }

        // The clip's first frame, or a plate with its category's symbol while it isn't downloaded.
        static Bitmap AerialThumb(Aerial.Clip a)
        {
            string key = "aerial|" + (a.Now == Aerial.State.Ready ? a.File : a.Category + a.Time);
            Bitmap b;
            lock (thumbs) if (thumbs.TryGetValue(key, out b)) return b;
            b = new Bitmap(328, 206);
            using (var g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                if (a.Now == Aerial.State.Ready && System.IO.File.Exists(Aerial.Still(a)))
                    using (var still = new Bitmap(Aerial.Still(a))) g.DrawImage(still, 0, 0, b.Width, b.Height);
                else
                {
                    Color top = a.Time == "night" ? Color.FromArgb(28, 32, 62) : a.Time == "sunset" ? Color.FromArgb(214, 112, 82) : Color.FromArgb(84, 146, 210);
                    using (var fill = new LinearGradientBrush(new Rectangle(0, 0, b.Width, b.Height), top, Color.FromArgb(24, 34, 48), 90f)) g.FillRectangle(fill, 0, 0, b.Width, b.Height);
                    Symbol(g, a.Category, b.Width / 2f, b.Height / 2f);
                }
            }
            lock (thumbs) thumbs[key] = b;
            return b;
        }

        // Line symbols in the SF Symbols manner: mountain, buildings, globe, fish.
        static void Symbol(Graphics g, string category, float x, float y)
        {
            using (var p = new Pen(Color.FromArgb(230, 255, 255, 255), 5f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                if (category == "Landscapes") g.DrawLines(p, new[] { new PointF(x - 48, y + 28), new PointF(x - 14, y - 24), new PointF(x + 6, y + 6), new PointF(x + 20, y - 10), new PointF(x + 48, y + 28), new PointF(x - 48, y + 28) });
                else if (category == "Cities") { g.DrawRectangle(p, x - 38, y - 10, 24, 40); g.DrawRectangle(p, x - 14, y - 32, 28, 62); g.DrawRectangle(p, x + 14, y - 2, 24, 32); }
                else if (category == "Space") { g.DrawEllipse(p, x - 34, y - 34, 68, 68); g.DrawEllipse(p, x - 15, y - 34, 30, 68); g.DrawLine(p, x - 34, y, x + 34, y); }
                else { g.DrawBezier(p, x - 30, y, x - 10, y - 32, x + 24, y - 28, x + 42, y); g.DrawBezier(p, x - 30, y, x - 10, y + 32, x + 24, y + 28, x + 42, y); g.DrawLines(p, new[] { new PointF(x - 30, y), new PointF(x - 48, y - 18), new PointF(x - 48, y + 18), new PointF(x - 30, y) }); }
            }
        }
    }
}
