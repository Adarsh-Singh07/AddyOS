// StandBy screens: the list of everything StandBy can show (clock faces and widget layouts), which of them the user
// swipes between and which comes first, and the preview pictures for Settings (drawn by "--screensaver thumbs").

extern alias pf;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using pf::System.Windows.Controls;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MacDock
{
    static class StandByScreens
    {
        public sealed class Screen
        {
            public string Id, Name;
            public bool Weather { get { return Id.Contains("weather"); } } // shown only while the weather switch is on
        }

        static List<Screen> all;
        public static List<Screen> All
        {
            get
            {
                if (all != null) return all;
                var l = new List<Screen>();
                for (int i = 0; i < StandByState.Faces.Length; i++) l.Add(new Screen { Id = "face:" + StandByState.Faces[i], Name = StandByState.FaceNames[i] });
                foreach (string[] p in new[]
                {
                    new[] { "clock+calendar", "Clock and calendar" }, new[] { "round+calendar", "Round clock and calendar" },
                    new[] { "clock+screentime", "Clock and Screen Time" }, new[] { "clock+weather", "Clock and weather" },
                    new[] { "clock+agenda", "Clock and events" }, new[] { "date+calendar", "Date and calendar" },
                    new[] { "date+weather", "Date and weather" }, new[] { "date+agenda", "Date and events" },
                    new[] { "widgets", "Widget stacks" }, new[] { "music", "Now Playing" }, new[] { "photos", "Photos with time" },
                }) l.Add(new Screen { Id = p[0], Name = p[1] });
                return all = l;
            }
        }

        static bool Known(string id) { return All.Any(s => s.Id == id); }

        // The screens swiped between, in list order. Without a choice yet: what the earlier switches showed.
        public static List<string> Chosen()
        {
            string stored = SetCfg.Get("standby-screens");
            List<string> ids = stored == null ? null : stored.Split(',').Where(Known).ToList();
            if (ids != null && ids.Count > 0) return All.Select(s => s.Id).Where(ids.Contains).ToList();
            var first = new List<string> { Known("face:" + Saver.StandByFace) ? "face:" + Saver.StandByFace : "face:digital" };
            if (SetCfg.GetBool("standby-page-widgets", true)) first.Add("widgets");
            if (SetCfg.GetBool("standby-page-calendar", true)) first.Add("date+calendar");
            if (Saver.StandByWeather) first.Add("date+weather");
            if (SetCfg.GetBool("standby-page-music", true)) first.Add("music");
            if (SetCfg.GetBool("standby-page-photos", true)) first.Add("photos");
            return All.Select(s => s.Id).Where(first.Contains).ToList();
        }

        public static string Start()
        {
            List<string> chosen = Chosen();
            string s = SetCfg.Get("standby-start");
            if (s != null && chosen.Contains(s)) return s;
            string face = "face:" + Saver.StandByFace;
            return chosen.Contains(face) ? face : chosen[0];
        }

        static void Store(List<string> ids)
        {
            SetCfg.Set("standby-screens", string.Join(",", All.Select(s => s.Id).Where(ids.Contains)), false);
            if (ids.Any(i => i.Contains("weather")) && !Saver.StandByWeather) SetCfg.SetBool("standby-weather", true); // choosing a weather screen asks for weather
        }

        // Adds or removes a screen from the swipe list; the last one stays.
        public static void Toggle(string id)
        {
            List<string> ids = Chosen();
            string start = Start();
            if (ids.Contains(id)) { if (ids.Count < 2) return; ids.Remove(id); } else ids.Add(id);
            Store(ids);
            SetCfg.Set("standby-start", ids.Contains(start) ? start : ids[0], false);
        }

        public static void SetStart(string id)
        {
            List<string> ids = Chosen();
            if (!ids.Contains(id)) ids.Add(id);
            Store(ids);
            SetCfg.Set("standby-start", id, false);
        }

        // ---------- preview pictures ----------

        public static string ThumbFolder { get { return Path.Combine(AppPaths.DataDir, "standby-thumbs"); } }
        public static string ThumbFile(string id) { return Path.Combine(ThumbFolder, id.Replace(':', '-').Replace('+', '_') + ".png"); }

        // Changes when the pictures should be drawn again: another build, another colour, another day.
        public static string ThumbStamp
        {
            get
            {
                var exe = new FileInfo(System.Windows.Forms.Application.ExecutablePath);
                return exe.Length + " " + exe.LastWriteTimeUtc.Ticks + " " + Saver.StandByColour + " " + DateTime.Today.ToString("yyyyMMdd");
            }
        }

        public static bool ThumbsCurrent
        {
            get { try { return File.ReadAllText(Path.Combine(ThumbFolder, "stamp.txt")) == ThumbStamp && All.All(s => File.Exists(ThumbFile(s.Id))); } catch { return false; } }
        }

        // The "--screensaver thumbs" process: every screen drawn off screen (no window) and saved as a small picture.
        public static void DrawThumbs()
        {
            Directory.CreateDirectory(ThumbFolder);
            string photos = Saver.PhotoFolder;
            var library = new SaverPhotos.Library(string.IsNullOrWhiteSpace(photos) ? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) : photos);
            library.Files.Wait(8000);
            foreach (Screen screen in All)
            {
                try
                {
                    string id = screen.Id;
                    var args = new Dictionary<string, string> { { "screens", id }, { "night", "off" }, { "animate", "off" }, { "charge", "off" }, { "nosave", "on" }, { "thumb", "on" } };
                    Func<string, string> opt = name => { string v; return args.TryGetValue(name, out v) ? v : null; };
                    var state = new StandByState(opt, library);
                    var scene = new SaverStandBy(state);
                    var host = new Grid { Width = 1280, Height = 720, Background = Brushes.Black };
                    host.Children.Add(scene.Root);
                    for (int pass = 0; pass < (id == "photos" ? 12 : 3); pass++)
                    {
                        host.Measure(new Size(1280, 720)); host.Arrange(new Rect(0, 0, 1280, 720)); host.UpdateLayout();
                        scene.Frame(20 + pass * 2, 1280, 720);
                        System.Threading.Thread.Sleep(id == "photos" ? 250 : 60);
                    }
                    host.UpdateLayout();
                    var picture = new RenderTargetBitmap(320, 180, 24, 24, PixelFormats.Pbgra32);
                    picture.Render(host);
                    var png = new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(picture));
                    string file = ThumbFile(id);
                    using (var f = File.Create(file + ".tmp")) png.Save(f);
                    File.Delete(file); File.Move(file + ".tmp", file);
                }
                catch (Exception e) { Program.Log("SAVER thumb " + screen.Id + ": " + e.Message); }
            }
            File.WriteAllText(Path.Combine(ThumbFolder, "stamp.txt"), ThumbStamp);
            Program.Log("SAVER thumbs drawn: " + All.Count(s => File.Exists(ThumbFile(s.Id))) + " of " + All.Count);
        }
    }
}
