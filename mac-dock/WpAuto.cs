// Auto change wallpaper (off by default). No timer of its own: the wallpapers' once-a-minute clock asks whether a change
// is due by the wall clock, so sleep, restarts and Explorer restarts need no special care. Nothing is downloaded: the
// pictures are the built-in ones, ones the online gallery already saved, or the files of a folder the user picks.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows.Forms;

namespace MacDock
{
    static class WpAuto
    {
        public static readonly string[] Intervals = { "5 minutes", "15 minutes", "30 minutes", "Hour", "Day", "Sign-in and wake" };
        static readonly int[] Minutes = { 5, 15, 30, 60, 1440, 0 };
        public static readonly string[] Orders = { "Random", "In order" };

        public static bool On { get { return SetCfg.GetBool("wallpaper-auto", false); } }
        public static int Interval { get { int m, i = int.TryParse(SetCfg.Get("wallpaper-auto-every"), out m) ? Array.IndexOf(Minutes, m) : -1; return i < 0 ? 3 : i; } }
        public static bool InOrder { get { return SetCfg.Get("wallpaper-auto-order") == "order"; } }
        public static string Folder { get { return SetCfg.Get("wallpaper-auto-folder") ?? ""; } }

        // "All pictures", each built-in group, then the user's folder.
        public static string[] Sources { get { return new[] { "All pictures" }.Concat(Wallpapers.Groups).Concat(new[] { "My folder" }).ToArray(); } }
        public static int Source { get { int i = Array.IndexOf(Sources, SetCfg.Get("wallpaper-auto-source")); return i < 0 ? 0 : i; } }

        public static void SetOn(bool on)
        {
            if (on) { Stamp(); SetCfg.Set("wallpaper-auto-session", Session(), false); }
            SetCfg.SetBool("wallpaper-auto", on);
            SetCfg.SetBool("wallpaper-auto-chosen", true); // switched by the user in this or a later version
        }
        public static void SetInterval(int i) { SetCfg.Set("wallpaper-auto-every", Minutes[i].ToString(), false); Stamp(); }

        static void Stamp() { SetCfg.Set("wallpaper-auto-last", DateTime.UtcNow.Ticks.ToString(), false); }

        static volatile bool woke;
        static bool hooked;

        public static void Watch()
        {
            if (hooked) return;
            hooked = true;
            // A switch left on without the user ever having used it goes off.
            if (On && !SetCfg.GetBool("wallpaper-auto-chosen", false)) { SetCfg.SetBool("wallpaper-auto", false); Program.Log("Wallpaper auto change was on without being chosen: switched off"); }
            Program.Log("Wallpaper auto change is " + (On ? "on, every " + Intervals[Interval] : "off"));
            Microsoft.Win32.SystemEvents.PowerModeChanged += (s, e) => { if (e.Mode == Microsoft.Win32.PowerModes.Resume) { woke = true; Wallpapers.Sync(); } };
        }

        // Whether the clock (or a new sign-in or wake) calls for the next picture now. A change held back by battery saver
        // or a fullscreen app stays due and happens afterwards.
        public static bool Due()
        {
            if (!On || SystemInfo.Saver || Fullscreen.Active) return false;
            int every = Minutes[Interval];
            if (every == 0) return woke || SetCfg.Get("wallpaper-auto-session") != Session();
            long last;
            if (!long.TryParse(SetCfg.Get("wallpaper-auto-last"), out last)) { Stamp(); return false; }
            double gone = (DateTime.UtcNow - new DateTime(last, DateTimeKind.Utc)).TotalMinutes;
            if (gone < 0) { Stamp(); return false; } // the clock was set back
            return gone >= every;
        }

        public static void Done() { woke = false; Stamp(); if (Minutes[Interval] == 0) SetCfg.Set("wallpaper-auto-session", Session(), false); }

        // The choices as design keys ("name", "online:file", "folder:path"), in a stable order.
        public static List<string> Pool()
        {
            var list = new List<string>();
            int source = Source;
            if (source == Sources.Length - 1)
            {
                if (Directory.Exists(Folder))
                    list.AddRange(Directory.GetFiles(Folder).Where(IsPicture).OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase).Select(f => "folder:" + f));
                return list;
            }
            for (int i = 0; i < Wallpapers.Count; i++) if ((source == 0 || Wallpapers.GroupOf(i) == source - 1) && Wallpapers.Available(i)) list.Add(Wallpapers.Name(i)); // downloaded ones only
            if (source == 0) list.AddRange(WpPlace.OnlineFiles().Select(f => "online:" + Path.GetFileName(f)));
            return list;
        }

        public static bool IsPicture(string f)
        {
            string e = Path.GetExtension(f).ToLowerInvariant();
            return e == ".jpg" || e == ".jpeg" || e == ".png" || e == ".bmp";
        }

        static readonly Random random = new Random();

        // The key after "current"; null when there is nothing else to show.
        public static string Next(string current)
        {
            List<string> pool = Pool();
            int at = pool.FindIndex(k => string.Equals(k, current, StringComparison.OrdinalIgnoreCase));
            if (pool.Count == 0 || (pool.Count == 1 && at == 0)) return null;
            if (InOrder) return pool[(at + 1) % pool.Count];
            if (at < 0) return pool[random.Next(pool.Count)];
            int pick = random.Next(pool.Count - 1);
            return pool[pick >= at ? pick + 1 : pick];
        }

        // The Windows sign-in this process belongs to: a new number after every sign-in.
        [DllImport("advapi32.dll")] static extern bool GetTokenInformation(IntPtr token, int kind, byte[] info, int length, out int used);

        static string Session()
        {
            using (var me = WindowsIdentity.GetCurrent())
            {
                var info = new byte[64]; int used;
                // TOKEN_STATISTICS: token id, then the logon session id at offset 8
                return GetTokenInformation(me.Token, 10, info, info.Length, out used) ? BitConverter.ToInt64(info, 8).ToString("x") : "";
            }
        }
    }

    sealed partial class SettingsForm
    {
        void WallpaperAutoPage()
        {
            Head("Auto change");
            SetCard c = NewCard();
            Toggle(c, "Change the wallpaper automatically", WpAuto.On, v => { WpAuto.SetOn(v); BeginInvoke((Action)RebuildWallpaper); });
            PickerRow(c, "Every", WpAuto.Intervals, WpAuto.Interval, i => { WpAuto.SetInterval(i); return true; }, "");
            PickerRow(c, "Pictures", WpAuto.Sources, WpAuto.Source, i => { SetCfg.Set("wallpaper-auto-source", WpAuto.Sources[i], false); OnUi(RebuildWallpaper); return true; }, "");
            if (WpAuto.Source == WpAuto.Sources.Length - 1)
                Drill(c, RowSymbol.Folder, "Folder", WpAuto.Folder.Length == 0 ? "Choose..." : Path.GetFileName(WpAuto.Folder.TrimEnd('\\')), () =>
                {
                    using (var d = new FolderBrowserDialog { Description = "Choose a folder of pictures", SelectedPath = WpAuto.Folder })
                        if (d.ShowDialog(this) == DialogResult.OK) { SetCfg.Set("wallpaper-auto-folder", d.SelectedPath, true); RebuildWallpaper(); }
                });
            PickerRow(c, "Order", WpAuto.Orders, WpAuto.InOrder ? 1 : 0, i => { SetCfg.Set("wallpaper-auto-order", i == 1 ? "order" : "random", false); return true; }, "");
            if (Wallpapers.Mode == 0) Note("Paused while Time of day is selected.");
            else
            {
                c = NewCard();
                Drill(c, RowSymbol.Clock, "Change now", WpAuto.Pool().Count + " pictures", () => ApplyWallpaper(Wallpapers.ChangeNow));
                if (!Wallpapers.On) Note("Starts when a MacDock wallpaper is in use.");
            }
            Note("Uses downloaded pictures; waits on battery saver and fullscreen.");
            statusNote = Note("");
        }
    }
}
