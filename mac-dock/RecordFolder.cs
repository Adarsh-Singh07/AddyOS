// Where MacDock's screen recordings are saved.
// Setting (dock.txt): record-folder (absent: Videos\Screen Recordings). A folder that refuses writes falls back to
// %LOCALAPPDATA%\MacDock\Recordings with a pop-up.

using System;
using System.Diagnostics;
using System.IO;

namespace MacDock
{
    static class RecordFolder
    {
        public static string Default { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Screen Recordings"); } }
        public static string Fallback { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MacDock", "Recordings"); } }
        public static string Custom { get { string s = SetCfg.Get("record-folder"); return string.IsNullOrWhiteSpace(s) ? null : s; } }
        public static string Current { get { return Custom ?? Default; } }

        // The folder to save into right now.
        public static string Resolve()
        {
            string want = Current, why = ShotFolder.Problem(want);
            if (why == null) return want;
            Program.Log("Recording folder " + want + ": " + why);
            ScreenCapture.Toast("Can't save to " + ShotFolder.Short(want) + ": using MacDock's folder");
            Directory.CreateDirectory(Fallback);
            return Fallback;
        }

        // Returns the problem, or null after saving the choice.
        public static string Choose(string folder)
        {
            string why = ShotFolder.Problem(folder);
            if (why == null) SetCfg.Set("record-folder", folder, true);
            return why;
        }

        public static void Reset() { SetCfg.Set("record-folder", null, true); }

        public static void Open()
        {
            try { Process.Start(new ProcessStartInfo(Resolve()) { UseShellExecute = true }); }
            catch (Exception e) { Program.Log("Open recordings folder: " + e.Message); ScreenCapture.Toast("Couldn't open the recordings folder"); }
        }
    }
}
