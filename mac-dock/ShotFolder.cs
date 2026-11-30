// Where screenshots are saved: one folder for the island, the screenshot widgets, the menu bar and Control Center.
// Setting (dock.txt): capture-folder (absent: Pictures\Screenshots). A folder that refuses writes (unplugged drive,
// Controlled folder access) falls back to %LOCALAPPDATA%\MacDock\Screenshots with a pop-up.

using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace MacDock
{
    static class ShotFolder
    {
        public static string Default { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots"); } }
        public static string Fallback { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MacDock", "Screenshots"); } }
        public static string Custom { get { string s = SetCfg.Get("capture-folder"); return string.IsNullOrWhiteSpace(s) ? null : s; } }
        public static string Current { get { return Custom ?? Default; } }

        // Null when the folder exists (or could be made) and a file can be written in it; otherwise why not.
        public static string Problem(string folder)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathRooted(folder)) return "Choose a full folder path.";
                string root = Path.GetPathRoot(folder);
                if (root.Length < 3) return "Choose a full folder path.";
                if (!root.StartsWith("\\\\") && !new DriveInfo(root).IsReady) return "Drive " + root + " is not available.";
                Directory.CreateDirectory(folder);
                string probe = Path.Combine(folder, "macdock-write-test-" + Guid.NewGuid().ToString("N") + ".tmp");
                using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 16, FileOptions.DeleteOnClose)) { }
                return null;
            }
            catch (Exception e) { return e.Message; }
        }

        // The folder to save into right now.
        public static string Resolve()
        {
            string want = Current, why = Problem(want);
            if (why == null) return want;
            Program.Log("Screenshot folder " + want + ": " + why);
            ScreenCapture.Toast("Can't save to " + Short(want) + ": using MacDock's folder");
            Directory.CreateDirectory(Fallback);
            return Fallback;
        }

        internal static string Short(string p) { return p.Length <= 38 ? p : p.Substring(0, 3) + "…" + p.Substring(p.Length - 32); }

        // Returns the problem, or null after saving the choice.
        public static string Choose(string folder)
        {
            string why = Problem(folder);
            if (why == null) SetCfg.Set("capture-folder", folder, true);
            return why;
        }

        public static void Reset() { SetCfg.Set("capture-folder", null, true); }

        static int picking;

        // Folder dialog on its own thread, for places that have no window to own it (the island sheet).
        public static void PickAsync()
        {
            if (Interlocked.Exchange(ref picking, 1) != 0) return;
            var t = new Thread(() =>
            {
                try
                {
                    using (var owner = new Form { TopMost = true, ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None, Opacity = 0, Size = new Size(1, 1), StartPosition = FormStartPosition.CenterScreen })
                    using (var d = new FolderBrowserDialog { Description = "Choose where MacDock saves screenshots (any drive)", ShowNewFolderButton = true })
                    {
                        if (Directory.Exists(Current)) d.SelectedPath = Current;
                        owner.Show(); owner.Activate();
                        if (d.ShowDialog(owner) != DialogResult.OK) return;
                        string why = Choose(d.SelectedPath);
                        ScreenCapture.Toast(why == null ? "Screenshots save to " + Short(d.SelectedPath) : "Can't save there: folder unchanged");
                    }
                }
                catch (Exception e) { Program.Log("Choose screenshot folder: " + e.Message); }
                finally { Interlocked.Exchange(ref picking, 0); }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
        }

        public static void Open()
        {
            try { Process.Start(new ProcessStartInfo(Resolve()) { UseShellExecute = true }); }
            catch (Exception e) { Program.Log("Open screenshot folder: " + e.Message); ScreenCapture.Toast("Couldn't open the screenshot folder"); }
        }
    }
}
