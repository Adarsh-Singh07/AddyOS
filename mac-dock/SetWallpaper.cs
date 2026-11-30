// Settings page "Wallpaper": MacDock's own wallpapers (Wallpapers.cs) with a master switch, or any picture file.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class SettingsForm
    {
        // Thumbnails never change: keep them for the life of the dock.
        static readonly Dictionary<string, Bitmap> thumbs = new Dictionary<string, Bitmap>();

        static Bitmap DrawThumb(int design, int look)
        {
            const int W = 328, H = 206;
            if (look != 0) return Wallpapers.Render(design, look == 2, W, H);
            var b = new Bitmap(W, H);
            using (var g = Graphics.FromImage(b))
            {
                // Light on the left of a slanted line, dark on the right.
                using (var day = Wallpapers.Render(design, false, W, H))
                using (var night = Wallpapers.Render(design, true, W, H))
                using (var dark = new TextureBrush(night))
                {
                    g.DrawImageUnscaled(day, 0, 0);
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.FillPolygon(dark, new[] { new PointF(W * 0.62f, 0), new PointF(W, 0), new PointF(W, H), new PointF(W * 0.38f, H) });
                }
            }
            return b;
        }

        void WallpaperPage()
        {
            Head("MacDock wallpapers");
            SetCard c = NewCard();
            int look = Wallpapers.Look;
            Toggle(c, "Use a MacDock wallpaper", Wallpapers.On, v => ApplyWallpaper(() => v ? Wallpapers.Enable(Math.Max(0, Wallpapers.Chosen), Wallpapers.Look) : Wallpapers.Disable()));
            PickerRow(c, "Appearance", Wallpapers.Looks, look, i =>
            {
                if (Wallpapers.On && Wallpapers.Chosen >= 0) ApplyWallpaper(() => Wallpapers.Enable(Wallpapers.Chosen, i));
                else { SetCfg.Set("wallpaper-look", Wallpapers.Looks[i].ToLowerInvariant(), false); BeginInvoke((Action)(() => { if (current == "wallpaper") BuildPage(current); })); }
                return true;
            }, "Couldn't change the appearance.");
            Note("Dynamic switches between the light and dark picture with the Windows theme. Turning this off brings back your previous picture.");

            // One grid per group. Pictures not drawn yet appear one after another.
            var missing = new List<Tuple<SetWallGrid, int, int>>();
            for (int group = 0; group < Wallpapers.Groups.Length; group++)
            {
                Head(Wallpapers.Groups[group]);
                var grid = new SetWallGrid();
                grid.Tag = "grid";
                var shown = new List<int>();
                for (int i = 0; i < Wallpapers.Count; i++)
                {
                    if (Wallpapers.GroupOf(i) != group) continue;
                    Bitmap b;
                    lock (thumbs) thumbs.TryGetValue(i + "|" + look, out b);
                    if (b == null) missing.Add(Tuple.Create(grid, shown.Count, i));
                    shown.Add(i);
                    grid.Cells.Add(new SetWallGrid.Cell { Title = Wallpapers.Name(i), Thumb = b });
                }
                grid.Selected = Wallpapers.On ? shown.IndexOf(Wallpapers.Chosen) : -1;
                grid.Picked += pick => ApplyWallpaper(() => Wallpapers.Enable(shown[pick], Wallpapers.Look));
                Add(grid);
            }
            if (missing.Count > 0) FillThumbs(missing, look);

            Head("Your own picture");
            c = NewCard();
            PickerRow(c, "Picture style", SetSys.StyleNames, SetSys.StyleIndex(), i => SetSys.SetStyle(i), "Couldn't change the picture style.");
            Link(c, "Choose from file...", null, () =>
            {
                using (var d = new OpenFileDialog())
                {
                    d.Title = "Choose a wallpaper";
                    d.Filter = "Images (*.jpg;*.jpeg;*.png;*.bmp;*.gif)|*.jpg;*.jpeg;*.png;*.bmp;*.gif|All files (*.*)|*.*";
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    string f = d.FileName;
                    ApplyWallpaper(() => { Wallpapers.Release(); return SetSys.SetWallpaper(f); });
                }
            });
            statusNote = Note("");
        }

        // Draws off the UI thread; stops as soon as the page that wanted the pictures is gone.
        void FillThumbs(List<Tuple<SetWallGrid, int, int>> wanted, int look)
        {
            System.Threading.Tasks.Task.Run(() =>
            {
                foreach (var w in wanted)
                {
                    SetWallGrid grid = w.Item1;
                    if (grid.IsDisposed || IsDisposed) return;
                    try
                    {
                        string key = w.Item3 + "|" + look;
                        Bitmap b;
                        lock (thumbs) thumbs.TryGetValue(key, out b);
                        if (b == null) { b = DrawThumb(w.Item3, look); lock (thumbs) thumbs[key] = b; }
                        int cell = w.Item2;
                        OnUi(() => { if (grid.IsDisposed) return; grid.Cells[cell].Thumb = b; grid.Invalidate(); });
                    }
                    catch (Exception ex) { Program.Log(ex); return; }
                }
            });
        }

        void ApplyWallpaper(Func<bool> apply)
        {
            SetStatus("Drawing the 4K picture...");
            System.Threading.Tasks.Task.Run(() =>
            {
                bool ok = false;
                try { ok = apply(); } catch (Exception ex) { Program.Log(ex); }
                OnUi(() =>
                {
                    if (current != "wallpaper") return;
                    BuildPage(current);
                    if (!ok) SetStatus("Couldn't set the wallpaper. Windows refused it or there is no earlier picture to restore.");
                });
            });
        }
    }
}
