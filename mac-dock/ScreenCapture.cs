// THE shared screenshot helper (island, dock widget, menu bar, Control Center all go through it).
//   ScreenCapture.Take(ShotKind.Region, delaySeconds, save);   // call on a UI thread
//   ShotKind.Repeat re-shoots the last selected area. done: a caller's own preview.
// Region and window picking is ShotPicker.cs.
// save = true: PNG in the chosen folder (ShotFolder.cs) and on the clipboard. false: clipboard only.
// Taken is raised (on the calling UI thread) after every successful capture; CountdownLeft is > 0 during a delay.
// Recording lives in Capture.cs.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace MacDock
{
    enum ShotKind { Full, Monitor, Region, Window, Repeat, Rect }

    sealed class Shot
    {
        public Bitmap Image;        // owned by the receiver of Taken; clone it to keep it past the next capture
        public string Path;         // null for clipboard-only
        public ShotKind Kind;
        public Rectangle Area;      // screen coordinates
    }

    static partial class ScreenCapture
    {
        public static event Action<Shot> Taken;
        public static bool SaveToFile { get { return SetCfg.GetBool("capture-save", true); } set { SetCfg.SetBool("capture-save", value); } }

        [DllImport("dwmapi.dll")] static extern int DwmFlush();

        static System.Windows.Forms.Timer wait;
        static DateTime due;
        static bool selecting;
        public static int CountdownLeft { get { return wait == null ? 0 : Math.Max(0, (int)Math.Ceiling((due - DateTime.Now).TotalSeconds)); } }
        public static void CancelCountdown() { if (wait != null) { wait.Stop(); wait.Dispose(); wait = null; } }

        public static bool Selecting { get { return selecting; } }

        // The last area picked with Region, in screen coordinates (empty: none yet).
        static Rectangle? lastRegion; // saved off the UI thread: the settings write can wait on a busy disk
        public static Rectangle LastRegion
        {
            get
            {
                if (lastRegion != null) return lastRegion.Value;
                string[] p = (SetCfg.Get("capture-region") ?? "").Split(',');
                int x, y, w, h;
                if (p.Length != 4 || !int.TryParse(p[0], out x) || !int.TryParse(p[1], out y) || !int.TryParse(p[2], out w) || !int.TryParse(p[3], out h) || w < 1 || h < 1) return Rectangle.Empty;
                return new Rectangle(x, y, w, h);
            }
            set
            {
                lastRegion = value;
                ThreadPool.QueueUserWorkItem(_ => SetCfg.Set("capture-region", value.X + "," + value.Y + "," + value.Width + "," + value.Height, false));
            }
        }

        public static void Take(ShotKind kind, int delaySeconds, bool save, Action<Shot> done = null, Rectangle rect = default(Rectangle))
        {
            if (selecting) return;
            CancelCountdown();
            if (CaptureCard.CloseCurrent()) DwmFlush(); // the previous popup must not be in the new picture
            if (kind == ShotKind.Repeat)
            {
                rect = LastRegion;
                rect.Intersect(SystemInformation.VirtualScreen);
                kind = rect.IsEmpty ? ShotKind.Region : ShotKind.Rect;
            }
            if (delaySeconds <= 0) { Run(kind, save, done, rect); return; }
            due = DateTime.Now.AddSeconds(delaySeconds);
            wait = new System.Windows.Forms.Timer { Interval = 100 };
            bool counting = true;
            wait.Tick += (s, e) =>
            {
                if (counting)
                {
                    if (DateTime.Now < due) return;
                    counting = false;
                    wait.Interval = 400; // let the countdown leave the screen
                    return;
                }
                CancelCountdown();
                Run(kind, save, done, rect);
            };
            wait.Start();
        }

        static void Run(ShotKind kind, bool save, Action<Shot> done, Rectangle rect)
        {
            try
            {
                Rectangle all = SystemInformation.VirtualScreen;
                Rectangle area = kind == ShotKind.Monitor ? Screen.FromPoint(Cursor.Position).Bounds : kind == ShotKind.Rect ? Rectangle.Intersect(rect, all) : all;
                if (area.Width < 1 || area.Height < 1) return;
                var bmp = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppPArgb);
                using (Graphics g = Graphics.FromImage(bmp)) g.CopyFromScreen(area.Location, Point.Empty, area.Size);
                if (kind == ShotKind.Region || kind == ShotKind.Window)
                {
                    selecting = true;
                    var picker = new ShotPicker(bmp, all, kind == ShotKind.Window);
                    picker.FormClosed += (s, e) =>
                    {
                        selecting = false;
                        Rectangle picked = picker.Picked;
                        picked.Intersect(new Rectangle(Point.Empty, bmp.Size));
                        if (picked.Width > 2 && picked.Height > 2)
                        {
                            var onScreen = new Rectangle(picked.X + all.X, picked.Y + all.Y, picked.Width, picked.Height);
                            if (kind == ShotKind.Region) LastRegion = onScreen;
                            try { Finish(Copy(bmp, picked), kind, save, done, onScreen); }
                            catch (Exception ex) { Fail(ex); }
                        }
                        bmp.Dispose();
                    };
                    picker.Show();
                    picker.Activate();
                    return;
                }
                Finish(bmp, kind, save, done, area);
            }
            catch (Exception e) { selecting = false; Fail(e); }
        }

        static void Fail(Exception e) { Program.Log("Screenshot: " + e.Message); Toast("Screenshot failed: " + e.Message); }

        // UI thread: only the preview happens here; the clipboard and the file are CaptureSave.cs, off this thread.
        static void Finish(Bitmap bmp, ShotKind kind, bool save, Action<Shot> done, Rectangle area)
        {
            var shot = new Shot { Image = bmp, Kind = kind, Area = area, Path = save ? Provisional() : null };
            Persist(Copy(bmp, new Rectangle(Point.Empty, bmp.Size)), shot);
            Action<Shot> h = done ?? Taken;
            if (h != null) h(shot);
            else CaptureCard.Show(shot); // takes over bmp
        }
    }
}
