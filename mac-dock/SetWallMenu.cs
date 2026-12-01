// Right-click on a wallpaper tile: delete a download or show the file in Explorer. Only files in MacDock's own
// wallpaper folders are ever deleted; the user's own pictures can only be shown.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class SettingsForm
    {
        MenuPopup tileMenu;

        void PopTileMenu(List<MenuEntry> entries, Point at)
        {
            if (tileMenu != null && !tileMenu.IsDisposed) tileMenu.Close();
            MenuPopup menu = null;
            menu = new MenuPopup(entries, at, 0, () => { if (tileMenu == menu) tileMenu = null; });
            tileMenu = menu;
            menu.Show();
        }

        static MenuEntry Entry(string text, string symbol, Action action)
        {
            MenuEntry e = MenuEntry.Item(text, null, action);
            e.Icon = symbol;
            return e;
        }

        static void Reveal(string file)
        {
            try { if (File.Exists(file)) Process.Start("explorer.exe", "/select,\"" + file + "\""); }
            catch (Exception ex) { Program.Log(ex); }
        }

        // what: shown in the menu. delete: null when there is nothing MacDock may delete.
        void TileMenu(Point at, string what, string show, bool inUse, string confirm, Action delete)
        {
            var list = new List<MenuEntry>();
            if (delete != null)
                list.Add(Entry("Delete Download", "trash", () =>
                {
                    if (!inUse && confirm == null) { DeleteTile(delete, false); return; }
                    // a second, short menu asks before a whole set or the picture in use goes
                    BeginInvoke((Action)(() => PopTileMenu(new List<MenuEntry>
                    {
                        MenuEntry.Item(confirm ?? "In use. Switch and delete?", null, null),
                        MenuEntry.Sep(),
                        Entry(inUse ? "Switch and Delete" : "Delete", "trash", () => DeleteTile(delete, inUse)),
                        MenuEntry.Item("Cancel", null, () => { })
                    }, at)));
                }));
            if (show != null && File.Exists(show)) list.Add(Entry("Show in Explorer", "folder", () => Reveal(show)));
            if (list.Count > 0) PopTileMenu(list, at);
        }

        void DeleteTile(Action delete, bool inUse)
        {
            BeginInvoke((Action)(() => ApplyWallpaper(() => { delete(); return true; })));
        }

        void PhotoMenu(Point at, int design)
        {
            var photos = Wallpapers.PhotosOf(design);
            if (!photos.Any(p => WpStore.Has(p) || p.Now != WpStore.State.None)) return; // nothing here
            bool inUse = Wallpapers.On && Wallpapers.Mode != 0 && Wallpapers.Chosen == design;
            var first = photos.FirstOrDefault(p => WpStore.Has(p));
            TileMenu(at, Wallpapers.Name(design), first == null ? null : WpStore.PathOf(first), inUse, null, () =>
            {
                if (inUse) Wallpapers.SwitchAway(i => i == design);
                WpStore.Delete(photos);
            });
        }

        void DaySetMenu(Point at, Wallpapers.DaySet set, bool inUse)
        {
            var photos = set.Photos.ToList();
            if (!photos.Any(p => WpStore.Has(p) || p.Now != WpStore.State.None)) return;
            var first = photos.FirstOrDefault(p => WpStore.Has(p));
            TileMenu(at, set.Name, first == null ? null : WpStore.PathOf(first), inUse, inUse ? "In use. Switch and delete all 4?" : "Delete all 4 photos of " + set.Name + "?", () =>
            {
                if (inUse) Wallpapers.SwitchAway(i => false);
                WpStore.Delete(photos);
            });
        }

        void ClipMenu(Point at, Aerial.Clip clip)
        {
            if (clip.Now == Aerial.State.None) return;
            bool inUse = Wallpapers.On && Wallpapers.UsingFile(Aerial.PathOf(clip));
            TileMenu(at, clip.Name, Aerial.PathOf(clip), inUse, "Delete the clip \"" + clip.Name + "\"?", () =>
            {
                if (inUse) Wallpapers.SwitchAway(i => false);
                lock (thumbs) foreach (string key in thumbs.Keys.Where(k => k.StartsWith("aerial|" + clip.File + "|")).ToList()) thumbs.Remove(key);
                Program.Log("Wallpaper deleted: " + clip.File + " (aerial clip, by right-click)");
                Aerial.Delete(clip);
            });
        }

        void OnlineMenu(Point at, string file)
        {
            bool inUse = Wallpapers.On && Wallpapers.UsingOnline(file);
            TileMenu(at, Path.GetFileName(file), file, inUse, null, () =>
            {
                // only a picture directly inside one of MacDock's download folders
                string full = Path.GetFullPath(file);
                if (!WpPlace.Ours(full) || !full.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)) return;
                if (inUse) Wallpapers.SwitchAway(i => false);
                File.Delete(full);
                File.Delete(Path.ChangeExtension(full, ".txt"));
                lock (thumbs) thumbs.Remove("online|" + file);
                Program.Log("Wallpaper deleted: " + Path.GetFileName(full) + " (online gallery, by right-click)");
            });
        }
    }
}
