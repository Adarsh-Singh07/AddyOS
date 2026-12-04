// Quick Look formats Windows' codecs don't cover by themselves: animated GIF, SVG and WebM.

using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace MacDock
{
    sealed partial class QuickLookWindow
    {
        string problem;              // why a file fell back to the plain card
        MemoryStream frames;         // an animated GIF's data; must outlive the picture
        System.Windows.Forms.Timer motion;
        string alias;                // our own .mkv name for a .webm file

        static string Scratch
        {
            get
            {
                string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MacDock", "scratch", "ql");
                Directory.CreateDirectory(d);
                return d;
            }
        }

        // null for a still GIF
        Bitmap LoadAnimation(string file)
        {
            if (new FileInfo(file).Length > 60000000) return null;
            var data = new MemoryStream(File.ReadAllBytes(file));
            var gif = new Bitmap(data);
            int count = gif.GetFrameCount(FrameDimension.Time);
            if (count < 2) { gif.Dispose(); data.Dispose(); return null; }
            byte[] delays = null;
            try { delays = gif.GetPropertyItem(0x5100).Value; } catch (ArgumentException) { }
            frames = data;
            int at = 0;
            motion = new System.Windows.Forms.Timer { Interval = 100 };
            motion.Tick += (s, e) =>
            {
                at = (at + 1) % count;
                gif.SelectActiveFrame(FrameDimension.Time, at);
                int ms = delays != null && delays.Length >= (at + 1) * 4 ? BitConverter.ToInt32(delays, at * 4) * 10 : 100;
                motion.Interval = ms < 20 ? 100 : ms;
                Invalidate();
            };
            motion.Start();
            return gif;
        }

        // Windows has no SVG codec: Edge draws it, off screen, as an <img> so nothing in the file can run.
        void LoadSvg()
        {
            var t = new Thread(() =>
            {
                string stem = null;
                try
                {
                    string edge = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe");
                    stem = Path.Combine(Scratch, Guid.NewGuid().ToString("N"));
                    File.WriteAllText(stem + ".html", "<body style='margin:0;background:#fff'><img style='width:100vw;height:100vh;object-fit:contain' src=\"" + new Uri(path).AbsoluteUri.Replace("\"", "%22") + "\">");
                    string args = "--headless --disable-gpu --hide-scrollbars --no-first-run --window-size=1600,1200 --user-data-dir=\"" + Path.Combine(Scratch, "edge") + "\" --screenshot=\"" + stem + ".png\" \"" + new Uri(stem + ".html").AbsoluteUri + "\"";
                    using (Process p = Process.Start(new ProcessStartInfo(edge, args) { UseShellExecute = false, CreateNoWindow = true })) p.WaitForExit(20000);
                    Bitmap b = null;
                    for (int i = 0; b == null && i < 50 && !gone; i++)
                    {
                        try { if (File.Exists(stem + ".png")) b = LoadPicture(stem + ".png"); } catch (Exception) { } // still being written
                        if (b == null) Thread.Sleep(100);
                    }
                    if (b == null) throw new IOException("Edge made no picture");
                    Post(() => { picture = b; info = ""; Invalidate(); }, b);
                }
                catch (Exception ex) { Program.Log("Quick Look SVG: " + ex.Message); Post(() => { info = "This SVG can't be previewed."; Invalidate(); }, null); }
                finally
                {
                    if (stem != null) { Drop(stem + ".html"); Drop(stem + ".png"); }
                }
            }) { IsBackground = true };
            t.Start();
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool CreateHardLink(string name, string existing, IntPtr security);

        // Windows plays WebM (a Matroska file) but WPF's player refuses the extension, so it gets a .mkv name of our own.
        void PlayMedia()
        {
            if (!path.EndsWith(".webm", StringComparison.OrdinalIgnoreCase)) { Play(path); return; }
            var t = new Thread(() =>
            {
                try
                {
                    foreach (string old in Directory.GetFiles(Scratch, "*.mkv")) Drop(old);
                    string made = Path.Combine(Scratch, Guid.NewGuid().ToString("N") + ".mkv");
                    if (!CreateHardLink(made, path, IntPtr.Zero)) File.Copy(path, made);
                    alias = made;
                    if (gone) { Drop(made); return; }
                    Post(() => Play(made), null);
                }
                catch (Exception ex) { Program.Log("Quick Look WebM: " + ex.Message); Post(() => { info = "This video can't be played."; stage.Visible = false; Invalidate(); }, null); }
            }) { IsBackground = true };
            t.Start();
        }

        void Play(string file)
        {
            media.Source = new Uri(file);
            media.Play(); playing = true; beat.Start();
        }

        // only ever our own scratch files
        static void Drop(string file) { try { File.Delete(file); } catch (Exception) { } }

        void StopExtras()
        {
            if (motion != null) motion.Dispose();
            if (alias != null) Drop(alias);
        }
    }
}
