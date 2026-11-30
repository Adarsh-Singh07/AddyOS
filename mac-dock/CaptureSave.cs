// Clipboard and file work for a finished screenshot, all off the UI thread (the disk and the clipboard can stall).
// GDI+ bitmaps share pixels after Clone and lock them while one is being saved, so every hand-off is a real copy
// (Copy), and the PNG is encoded to memory before anything touches the disk.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace MacDock
{
    static partial class ScreenCapture
    {
        static readonly HashSet<string> pending = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // An independent copy of "area" of a bitmap.
        internal static Bitmap Copy(Bitmap src, Rectangle area)
        {
            var b = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.DrawImage(src, new Rectangle(0, 0, area.Width, area.Height), area, GraphicsUnit.Pixel);
            }
            return b;
        }

        static string Stem() { return "Screenshot " + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss"); }

        // The name the file will most likely get, without touching the disk (the writer adjusts shot.Path if needed).
        static string Provisional()
        {
            string stem = Path.Combine(ShotFolder.Current, Stem()), p = stem + ".png";
            lock (pending) for (int i = 2; pending.Contains(p); i++) p = stem + " " + i + ".png";
            return p;
        }

        // Takes over "owned": copies it to the clipboard, then saves it when shot.Path is set.
        static void Persist(Bitmap owned, Shot shot)
        {
            string key = shot.Path;
            if (key != null) lock (pending) pending.Add(key);
            var t = new Thread(() =>
            {
                try
                {
                    try { var data = new DataObject(); data.SetImage(owned); Clipboard.SetDataObject(data, true, 10, 60); }
                    catch (Exception e) { Program.Log("Screenshot clipboard: " + e.Message); if (key == null) Toast("Clipboard is busy"); }
                    if (key != null) Store(owned, shot, key);
                }
                catch (Exception e) { Fail(e); }
                finally { owned.Dispose(); if (key != null) lock (pending) { pending.Remove(key); Monitor.PulseAll(pending); } }
            });
            t.SetApartmentState(ApartmentState.STA); // clipboard
            t.Start(); // foreground: an exit waits for the file to be written
        }

        static void Store(Bitmap b, Shot shot, string key)
        {
            using (var png = new MemoryStream())
            {
                b.Save(png, ImageFormat.Png);
                string dir = ShotFolder.Resolve(), path = Path.Combine(dir, Path.GetFileName(key));
                try { shot.Path = Write(png, path); }
                catch (Exception e)
                {
                    Program.Log("Screenshot save to " + path + ": " + e.Message);
                    Directory.CreateDirectory(ShotFolder.Fallback);
                    shot.Path = Write(png, Path.Combine(ShotFolder.Fallback, Path.GetFileName(key)));
                    Toast("That folder is blocked: screenshot saved in MacDock's folder");
                }
            }
        }

        // Writes under a temporary name, so the file appears only when complete; never replaces an existing one.
        static string Write(MemoryStream png, string path)
        {
            string stem = path.Substring(0, path.Length - 4);
            for (int i = 2; File.Exists(path); i++) path = stem + " " + i + ".png";
            using (var f = File.Create(path + ".tmp")) png.WriteTo(f);
            File.Move(path + ".tmp", path);
            return path;
        }

        public static string NewFile(string dir)
        {
            try { Directory.CreateDirectory(dir); }
            catch (Exception e) { Program.Log("Screenshot folder: " + e.Message); dir = ShotFolder.Fallback; Directory.CreateDirectory(dir); }
            string stem = Path.Combine(dir, Stem()), p = stem + ".png";
            lock (pending) for (int i = 2; File.Exists(p) || pending.Contains(p); i++) p = stem + " " + i + ".png";
            return p;
        }

        // For open and drag-out right after a capture: blocks until the file is on disk (a few seconds at most).
        public static bool WaitSaved(string path)
        {
            lock (pending)
                for (int i = 0; i < 50 && pending.Contains(path); i++) Monitor.Wait(pending, 100);
            return File.Exists(path);
        }
    }
}
