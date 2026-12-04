// Opens MacDock's own screenshots and recordings in Quick Look. Windows file associations are never touched.

using System;
using System.Diagnostics;
using System.IO;

namespace MacDock
{
    static class CaptureOpen
    {
        // from the capture card, thumbnail and popup
        public static bool On { get { return SetCfg.GetBool("quicklook-captures", true); } set { SetCfg.SetBool("quicklook-captures", value); } }
        // the same files opened from elsewhere in the dock
        public static bool Everywhere { get { return SetCfg.GetBool("quicklook-captures-dock", false); } set { SetCfg.SetBool("quicklook-captures-dock", value); } }

        public static void Open(string path)
        {
            if (On) QuickLook.Show(path);
            else Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }

        // True when the file is a capture and Quick Look took it (UI thread).
        public static bool FromDock(string path)
        {
            try
            {
                if (!Everywhere || !File.Exists(path)) return false;
                string x = Path.GetExtension(path).ToLowerInvariant();
                if (x != ".png" && x != ".jpg" && x != ".jpeg" && x != ".mp4") return false;
                string dir = Path.GetDirectoryName(Path.GetFullPath(path));
                if (!Same(dir, ShotFolder.Current) && !Same(dir, RecordFolder.Current)) return false;
                QuickLook.Show(path);
                return true;
            }
            catch (Exception ex) { Program.Log(ex); return false; }
        }

        static bool Same(string a, string b) { return string.Equals(a.TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase); }
    }
}
