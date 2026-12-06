using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;

namespace AddyOS
{
    // Windows Recycle Bin helpers: state query, empty, open, and its (empty/full) shell icon.
    static class RecycleBin
    {
        public const string Target = "[trash]";

        [StructLayout(LayoutKind.Sequential)] // 24 bytes on x64; Pack = 4 made the query fail, so the bin always looked empty
        struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHSTOCKICONINFO
        {
            public int cbSize; public IntPtr hIcon; public int iSysImageIndex; public int iIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szPath;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBinW(string root, ref SHQUERYRBINFO info);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBinW(IntPtr hwnd, string root, uint flags);
        [DllImport("shell32.dll")] static extern int SHGetStockIconInfo(int id, uint flags, ref SHSTOCKICONINFO info);
        [DllImport("shell32.dll")] static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

        const string DesktopIconsSubKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel";
        const string RecycleBinClsid = "{645FF040-5081-101B-9F08-00AA002F954E}";

        public static bool DesktopHidden
        {
            get { return SetCfg.GetBool("hide-desktop-trash", true); }
        }

        public static void SetDesktopHidden(bool hide)
        {
            SetCfg.SetBool("hide-desktop-trash", hide);
            ApplyDesktopVisibility(hide);
        }

        public static void SyncDesktopVisibility()
        {
            ApplyDesktopVisibility(DesktopHidden);
        }

        public static void ApplyDesktopVisibility(bool hide)
        {
            try
            {
                using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(DesktopIconsSubKey))
                {
                    if (key != null) key.SetValue(RecycleBinClsid, hide ? 1 : 0, Microsoft.Win32.RegistryValueKind.DWord);
                }
                SHChangeNotify(0x08000000, 0x0000, IntPtr.Zero, IntPtr.Zero); // SHCNE_ASSOCCHANGED | SHCNF_IDLIST
            }
            catch (Exception ex) { Program.Log("RecycleBin desktop visibility: " + ex.Message); }
        }

        // SHQueryRecycleBin counts every deleted file on every drive (0.4 s of processor time per call with 950 of them,
        // and the dock asks every 3 s). One deleted item in any drive's bin answers the question.
        static string sid;
        public static bool IsFull()
        {
            try
            {
                if (sid == null) using (var me = System.Security.Principal.WindowsIdentity.GetCurrent()) sid = me.User.Value;
                foreach (DriveInfo d in DriveInfo.GetDrives())
                {
                    if ((d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable) || !d.IsReady) continue;
                    string bin = Path.Combine(d.RootDirectory.FullName, "$Recycle.Bin", sid);
                    if (!Directory.Exists(bin)) continue;
                    foreach (string record in Directory.EnumerateFiles(bin, "$I*"))
                    {
                        string kept = Path.Combine(bin, "$R" + Path.GetFileName(record).Substring(2)); // a record without its file is left-over
                        if (File.Exists(kept) || Directory.Exists(kept)) return true;
                    }
                }
                return false;
            }
            catch { return Query(); }
        }

        static bool Query()
        {
            try
            {
                var i = new SHQUERYRBINFO { cbSize = Marshal.SizeOf(typeof(SHQUERYRBINFO)) };
                return SHQueryRecycleBinW(null, ref i) == 0 && i.i64NumItems > 0;
            }
            catch { return false; }
        }

        public static bool IsTarget(string t)
        {
            return t != null && (t.Equals(Target, StringComparison.OrdinalIgnoreCase)
                || t.StartsWith("shell:RecycleBinFolder", StringComparison.OrdinalIgnoreCase)
                || t.IndexOf("$Recycle.Bin", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        public static void Open()
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", "shell:RecycleBinFolder") { UseShellExecute = true }); } catch { }
        }

        // Sends files/folders to the Recycle Bin (undoable), showing only error dialogs.
        public static void Delete(string[] paths)
        {
            foreach (string p in paths)
            {
                try
                {
                    if (System.IO.Directory.Exists(p))
                        Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(p, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin, Microsoft.VisualBasic.FileIO.UICancelOption.DoNothing);
                    else if (System.IO.File.Exists(p))
                        Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(p, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin, Microsoft.VisualBasic.FileIO.UICancelOption.DoNothing);
                }
                catch { }
            }
        }

        public static void Empty()
        {
            // 0 = show the standard confirmation, progress UI and sound.
            try { SHEmptyRecycleBinW(IntPtr.Zero, null, 0); } catch { }
        }

        // SIID_RECYCLER = 31, SIID_RECYCLERFULL = 32; SHGSI_SYSICONINDEX = 0x4000.
        public static int IconIndex(bool full)
        {
            var s = new SHSTOCKICONINFO { cbSize = Marshal.SizeOf(typeof(SHSTOCKICONINFO)) };
            return SHGetStockIconInfo(full ? 32 : 31, 0x4000, ref s) == 0 ? s.iSysImageIndex : -1;
        }
    }
}
