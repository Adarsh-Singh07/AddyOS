// MacDock's own wallpapers: five original pictures in the manner of macOS stills, computed by WpStill.cs (nothing is
// shipped or downloaded). A chosen one is rendered once at 4K to <install folder>\wallpapers as a JPEG and set as
// the Windows desktop picture. "Dynamic" follows the Windows light / dark theme.

using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;

namespace MacDock
{
    static class Wallpapers
    {
        public static readonly string[] Groups = { "macOS Stills" };

        sealed class Design { public string Name; public int Group; public Func<int, int, bool, Bitmap> Paint; }

        static Design Art(string name, Func<int, int, bool, Bitmap> paint) { return new Design { Name = name, Paint = paint }; }

        static readonly Design[] Designs =
        {
            Art("Coast Dawn", WpStill.CoastDawn), Art("Violet Ribbons", WpStill.VioletRibbons), Art("Warm Bloom", WpStill.WarmBloom),
            Art("Golden Hills", WpStill.GoldenHills), Art("Misty Redwoods", WpStill.Redwoods)
        };

        public static int Count { get { return Designs.Length; } }
        public static string Name(int i) { return Designs[i].Name; }
        public static int GroupOf(int i) { return Designs[i].Group; }

        public static Bitmap Render(int i, bool dark, int w, int h) { return Designs[i].Paint(w, h, dark); }

        // ---- settings ----

        public static bool On { get { return SetCfg.GetBool("wallpaper-mac", false); } }
        public static readonly string[] Looks = { "Dynamic", "Light", "Dark" };

        public static int Look
        {
            get { int i = Array.FindIndex(Looks, l => string.Equals(l, SetCfg.Get("wallpaper-look"), StringComparison.OrdinalIgnoreCase)); return i < 0 ? 0 : i; }
        }

        // -1: none chosen, or the chosen one is no longer part of MacDock.
        public static int Chosen
        {
            get { return Array.FindIndex(Designs, d => string.Equals(d.Name, SetCfg.Get("wallpaper-design"), StringComparison.OrdinalIgnoreCase)); }
        }

        static bool DarkNow { get { int look = Look; return look == 2 || (look == 0 && !Theme.Read()); } }

        static string Dir { get { return Path.Combine(AppPaths.ExeDir, "wallpapers"); } }

        static bool Ours(string path) { return !string.IsNullOrEmpty(path) && path.StartsWith(Dir + "\\", StringComparison.OrdinalIgnoreCase); }

        // ---- apply / restore (call off the UI thread) ----

        static readonly object gate = new object();

        // Turns the feature on (remembering the picture it replaces) and shows the chosen design.
        public static bool Enable(int design, int look)
        {
            lock (gate)
            {
                string cur = SetSys.GetWallpaper();
                if (!Ours(cur))
                {
                    SetCfg.Set("wallpaper-prev", cur.Length == 0 ? null : cur, true);
                    SetCfg.Set("wallpaper-prev-style", SetSys.StyleIndex().ToString(), false);
                }
                SetCfg.Set("wallpaper-design", Designs[design].Name, false);
                SetCfg.Set("wallpaper-look", Looks[look].ToLowerInvariant(), false);
                bool ok = Show(true);
                if (ok) SetCfg.SetBool("wallpaper-mac", true);
                return ok;
            }
        }

        // Turns the feature off and puts the earlier picture back.
        public static bool Disable()
        {
            lock (gate)
            {
                SetCfg.SetBool("wallpaper-mac", false);
                return !Ours(SetSys.GetWallpaper()) || Restore();
            }
        }

        static bool Restore()
        {
            string prev = SetCfg.Get("wallpaper-prev");
            if (prev == null || !File.Exists(prev)) return false;
            int style;
            if (int.TryParse(SetCfg.Get("wallpaper-prev-style"), out style) && style >= 0 && style < SetSys.StyleNames.Length) SetSys.WriteStyle(style);
            return SetSys.SetWallpaper(prev);
        }

        // The user picked another picture: leave it alone from now on.
        public static void Release() { lock (gate) SetCfg.SetBool("wallpaper-mac", false); }

        static System.Threading.Timer clock;

        // Startup, every Windows setting change and every few minutes: switch light / dark when needed. Cheap when
        // nothing changed.
        public static void Sync()
        {
            if (clock == null) clock = new System.Threading.Timer(_ => Sync(), null, 120000, 120000);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    lock (gate)
                    {
                        Retire();
                        if (!On || Chosen < 0) return;
                        string cur = SetSys.GetWallpaper();
                        if (cur.Length > 0 && !Ours(cur)) { Program.Log("Wallpaper changed outside MacDock: MacDock wallpaper off"); SetCfg.SetBool("wallpaper-mac", false); return; }
                        Show(false);
                    }
                }
                catch (Exception ex) { Program.Log(ex); }
            });
        }

        const int Width = 3840, Height = 2160;

        static bool Show(bool fill)
        {
            int i = Chosen;
            if (i < 0) return false;
            bool dark = DarkNow;
            string path = Path.Combine(Dir, Designs[i].Name + "-" + (dark ? "dark" : "light") + "-" + Width + "x" + Height + ".jpg");
            if (!fill && string.Equals(path, SetSys.GetWallpaper(), StringComparison.OrdinalIgnoreCase) && File.Exists(path)) return true;
            if (!File.Exists(path))
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                Directory.CreateDirectory(Dir);
                string tmp = path + ".tmp";
                using (Bitmap b = Render(i, dark, Width, Height))
                using (var p = new EncoderParameters(1))
                {
                    p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 90L);
                    var jpeg = Array.Find(ImageCodecInfo.GetImageEncoders(), c => c.FormatID == ImageFormat.Jpeg.Guid);
                    b.Save(tmp, jpeg, p);
                }
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
                Program.Log("Wallpaper drawn in " + watch.ElapsedMilliseconds + " ms");
            }
            if (fill) SetSys.WriteStyle(0); // Fill
            bool ok = SetSys.SetWallpaper(path);
            Program.Log("Wallpaper " + Path.GetFileName(path) + (ok ? " set" : " refused"));
            return ok;
        }

        static void Delete(string file) { try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

        static bool Known(string file)
        {
            string name = Path.GetFileName(file);
            return Array.Exists(Designs, d => name.StartsWith(d.Name + "-light-", StringComparison.OrdinalIgnoreCase) || name.StartsWith(d.Name + "-dark-", StringComparison.OrdinalIgnoreCase));
        }

        // Pictures of designs that no longer exist: the desktop goes back to the earlier picture, then they are removed.
        static void Retire()
        {
            if (!Directory.Exists(Dir)) return;
            string cur = SetSys.GetWallpaper();
            if (Ours(cur) && !Known(cur))
            {
                if (!Restore()) return;
                Program.Log("Wallpaper " + Path.GetFileName(cur) + " is no longer part of MacDock: earlier picture restored");
                cur = SetSys.GetWallpaper();
            }
            foreach (string file in Directory.GetFiles(Dir)) if (!Known(file) && !string.Equals(file, cur, StringComparison.OrdinalIgnoreCase)) Delete(file);
        }
    }
}
