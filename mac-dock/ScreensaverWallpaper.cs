// Screensaver style "Wallpaper": the home screen's own wallpaper (the same downloaded video or picture file, nothing is
// downloaded or copied), the subtle transition from the desktop into it, "Lock Screen" with that transition, and the
// optional matching picture on the Windows lock screen.

extern alias pf;

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using pf::System.Windows.Controls;
using Rectangle = pf::System.Windows.Shapes.Rectangle;
using WinScreen = System.Windows.Forms.Screen;

namespace MacDock
{
    static partial class Saver
    {
        public static bool Transition { get { return SetCfg.GetBool("screensaver-lock-transition", true); } }
        public static bool LockSync { get { return SetCfg.GetBool("screensaver-lock-sync", false); } }

        [DllImport("user32.dll")] static extern bool LockWorkStation();

        static volatile bool lockSeen;
        static System.Threading.Timer lockAnyway;

        // MacDock's "Lock Screen" buttons. With the transition on, the screensaver process plays it and then locks; the
        // dock locks regardless a few seconds later, so a failure there can never leave the PC unlocked.
        public static void Lock()
        {
            try
            {
                if (Transition && !Running)
                {
                    lockSeen = false;
                    Launch(" lock style=wallpaper");
                    if (Running)
                    {
                        lockAnyway = new System.Threading.Timer(x => { if (!lockSeen) LockWorkStation(); }, null, 4500, Timeout.Infinite);
                        return;
                    }
                }
            }
            catch (Exception ex) { Program.Log(ex); }
            LockWorkStation();
        }

        // " at=<seconds> stamp=<ticks>": where the desktop's video is, so the screensaver carries on from there.
        static string VideoPlace()
        {
            double at = WpLayer.VideoSeconds;
            return at <= 0 ? "" : " at=" + at.ToString("0.###", CultureInfo.InvariantCulture) + " stamp=" + DateTime.UtcNow.Ticks;
        }

        static string synced;
        static int syncTicks, syncing;

        // Once every few seconds: if the desktop picture changed, give the Windows lock screen the same file. For a video
        // wallpaper that is its first frame (Windows can't play video on the lock screen).
        static void SyncLockScreen()
        {
            if (!LockSync) { synced = null; return; }
            if (++syncTicks % 5 != 1) return;
            string path = SetSys.GetWallpaper();
            if (path == synced || !File.Exists(path) || Interlocked.Exchange(ref syncing, 1) == 1) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var file = WinRt.Wait(Windows.Storage.StorageFile.GetFileFromPathAsync(path));
                    var set = Windows.System.UserProfile.LockScreen.SetImageFileAsync(file);
                    var wait = Stopwatch.StartNew();
                    while (set.Status == Windows.Foundation.AsyncStatus.Started && wait.ElapsedMilliseconds < 30000) Thread.Sleep(20);
                    if (set.Status != Windows.Foundation.AsyncStatus.Completed) throw new IOException(set.ErrorCode == null ? "no answer" : set.ErrorCode.Message);
                    Program.Log("Lock screen picture: " + Path.GetFileName(path));
                }
                catch (Exception ex) { Program.Log("Lock screen picture could not be set: " + ex.Message); }
                finally { synced = path; Interlocked.Exchange(ref syncing, 0); } // a refused picture is not retried until it changes
            });
        }

        // What the desktop shows now, for the first moment of the transition. Null if it can't be read.
        static BitmapSource Snapshot(System.Drawing.Rectangle area)
        {
            try
            {
                using (var shot = new System.Drawing.Bitmap(area.Width, area.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
                {
                    using (var g = System.Drawing.Graphics.FromImage(shot)) g.CopyFromScreen(area.Location, System.Drawing.Point.Empty, area.Size);
                    var bits = shot.LockBits(new System.Drawing.Rectangle(0, 0, shot.Width, shot.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, shot.PixelFormat);
                    try
                    {
                        var picture = BitmapSource.Create(shot.Width, shot.Height, 96, 96, PixelFormats.Pbgra32, null, bits.Scan0, bits.Stride * bits.Height, bits.Stride);
                        picture.Freeze();
                        return picture;
                    }
                    finally { shot.UnlockBits(bits); }
                }
            }
            catch (Exception ex) { Program.Log("SAVER desktop snapshot: " + ex.Message); return null; }
        }

        // The video's own first frame when there is one, else the picture Windows shows.
        static BitmapSource WallpaperPicture(string video)
        {
            try
            {
                string path = video == null ? null : Path.ChangeExtension(video, ".jpg");
                if (path == null || !File.Exists(path)) path = SetSys.GetWallpaper();
                if (!File.Exists(path)) return null;
                var picture = new BitmapImage();
                picture.BeginInit();
                picture.CacheOption = BitmapCacheOption.OnLoad;
                picture.UriSource = new Uri(path);
                picture.EndInit();
                picture.Freeze();
                return picture;
            }
            catch (Exception ex) { Program.Log("SAVER wallpaper picture: " + ex.Message); return null; }
        }
    }

    // The desktop (a snapshot) gives way to the wallpaper, which settles from slightly enlarged to its own size. Only
    // opacity and scale change, on the graphics card, once per display refresh.
    class SaverWallpaperScene : SaverScene
    {
        public const double Seconds = 0.9;
        const double VideoWait = 4; // longest the desktop stays while the video opens and finds its place
        readonly SaverVideo video;
        readonly Rectangle moving;
        double begin = -1;
        int frames;
        public bool Done { get; private set; }
        readonly Grid wall = new Grid();
        readonly ScaleTransform zoom = new ScaleTransform(1, 1);
        readonly bool animate;

        public SaverWallpaperScene(SaverVideo video, BitmapSource picture, BitmapSource desktop)
        {
            animate = desktop != null;
            if (desktop != null) Root.Children.Add(new Rectangle { Fill = new ImageBrush(desktop) { Stretch = Stretch.UniformToFill } });
            // the picture lies under the video: it shows until the first frame is decoded
            if (picture != null) wall.Children.Add(new Rectangle { Fill = new ImageBrush(picture) { Stretch = Stretch.UniformToFill } });
            this.video = video;
            if (video != null) wall.Children.Add(moving = new Rectangle { Fill = new DrawingBrush(video.Drawing) { Stretch = Stretch.UniformToFill }, Opacity = 0 });
            wall.RenderTransformOrigin = new Point(0.5, 0.5);
            wall.RenderTransform = zoom;
            if (animate) wall.Opacity = 0;
            Root.Children.Add(wall);
        }

        public bool OwnFade { get { return animate; } }

        public override void Frame(double t, double w, double h)
        {
            bool ready = video == null || video.Ready;
            if (ready && moving != null) moving.Opacity = 1; // black until the first frame is decoded
            if (!animate) { Done = true; return; }
            if (Done) return;
            if (begin < 0)
            {
                if (!ready && t < VideoWait) return;
                begin = t;
                // the frame stands still while the picture settles: no video frames to upload, so every refresh is drawn
                if (ready && video != null) video.Hold(true);
                Program.Log("SAVER transition from " + t.ToString("0.00", CultureInfo.InvariantCulture) + " s, video " + (video == null ? "none" : ready ? "playing" : "not ready"));
            }
            frames++;
            Done = t - begin >= Seconds;
            if (Done && video != null) video.Hold(false);
            if (Done) Program.Log("SAVER transition " + frames + " frames, " + ((frames - 1) / (t - begin)).ToString("0", CultureInfo.InvariantCulture) + " fps");
            double left = 1 - Math.Min(1, (t - begin) / Seconds), eased = 1 - left * left * left;
            wall.Opacity = eased;
            zoom.ScaleX = zoom.ScaleY = 1 + 0.045 * (1 - eased);
        }
    }
}
