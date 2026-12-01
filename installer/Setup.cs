// MacDock single-file installer: one exe, per-user (no admin), payload embedded as a zip resource.
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("MacDock Setup")]
[assembly: AssemblyDescription("Installer for MacDock (open source, per-user, no admin)")]
[assembly: AssemblyCompany("GadgetCue")]
[assembly: AssemblyProduct("MacDock")]
[assembly: AssemblyCopyright("Copyright (c) GadgetCue and MacDock contributors")]
[assembly: AssemblyVersion("3.4.0.0")]
[assembly: AssemblyFileVersion("3.4.0.0")]

static class Setup
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool MoveFileEx(string from, string to, int flags);
    static string logFile;
    // Every change is written to <install>\install.log (same idea as WacOS instalacao.log), so a user or a scanner can see exactly what was done.
    static void Log(string line) { try { if (logFile != null) File.AppendAllText(logFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + line + Environment.NewLine); } catch { } }
    // Removes the guard task of older versions through the Task Scheduler API (no schtasks.exe).
    static void DeleteGuardTask()
    {
        try
        {
            Type t = Type.GetTypeFromProgID("Schedule.Service"); object svc = Activator.CreateInstance(t);
            t.InvokeMember("Connect", BindingFlags.InvokeMethod, null, svc, null);
            object root = t.InvokeMember("GetFolder", BindingFlags.InvokeMethod, null, svc, new object[] { "\\" });
            root.GetType().InvokeMember("DeleteTask", BindingFlags.InvokeMethod, null, root, new object[] { "MacDockGuard", 0 });
        }
        catch { } // no such task
    }
    static void Extract(string dest)
    {
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
        using (var z = new ZipArchive(s))
            foreach (var e in z.Entries)
            {
                if (e.FullName.EndsWith("/")) continue;
                string t = Path.GetFullPath(Path.Combine(dest, e.FullName));
                if (!t.StartsWith(dest + Path.DirectorySeparatorChar)) continue; // no path escape
                Directory.CreateDirectory(Path.GetDirectoryName(t));
                e.ExtractToFile(t, true);
            }
    }
    // Anything of the person's that older versions kept in the install folder is copied out before it is deleted:
    // settings and downloaded wallpapers to %APPDATA%\MacDock (never over a newer file), captures to Videos and Pictures.
    static bool KeepUserData(string dest)
    {
        try
        {
            string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MacDock");
            foreach (string dir in new[] { dest, Path.Combine(dest, "bin") })
            {
                foreach (string name in new[] { "dock.txt", "iconmap.txt", "docksize.txt", "fanstyle.txt", "foldercolors.txt", "itemnames.txt", "launchpad-categories.txt", "launchpad-folders.txt", "launchpad-order.txt", "launchpad-pins.txt", "launchpad-sort.txt" })
                {
                    string from = Path.Combine(dir, name), to = Path.Combine(data, name);
                    if (File.Exists(from) && !File.Exists(to)) { Directory.CreateDirectory(data); File.Copy(from, to); }
                }
                CopyTree(Path.Combine(dir, "online-wallpapers"), Path.Combine(data, "online-wallpapers"));
                // downloaded wallpapers and Aerial clips go to Pictures, never away with the install folder
                string walls = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "MacDock Wallpapers");
                CopyTree(Path.Combine(dir, "wallpapers"), walls);
                CopyTree(Path.Combine(dir, "aerial"), Path.Combine(walls, "aerial"));
                string earlier = Path.Combine(dir, "photos"); // where earlier versions put photographs
                if (Directory.Exists(earlier))
                    foreach (string f in Directory.GetFiles(earlier, "*.jpg"))
                    {
                        Directory.CreateDirectory(Path.Combine(walls, "photos"));
                        string t = Path.Combine(walls, "photos", Path.GetFileName(f));
                        if (!File.Exists(t)) File.Copy(f, t);
                    }
                CopyTree(Path.Combine(dir, "Recordings"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "MacDock Recordings"));
                CopyTree(Path.Combine(dir, "Screenshots"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "MacDock Screenshots"));
            }
            return true;
        }
        catch { return false; }
    }
    static void CopyTree(string from, string to)
    {
        if (!Directory.Exists(from)) return;
        Directory.CreateDirectory(to);
        foreach (string f in Directory.GetFiles(from))
        {
            string t = Path.Combine(to, Path.GetFileName(f));
            for (int n = 2; File.Exists(t) && new FileInfo(t).Length != new FileInfo(f).Length; n++)
                t = Path.Combine(to, Path.GetFileNameWithoutExtension(f) + " (" + n + ")" + Path.GetExtension(f));
            if (!File.Exists(t)) File.Copy(f, t);
        }
        foreach (string d in Directory.GetDirectories(from)) CopyTree(d, Path.Combine(to, Path.GetFileName(d)));
    }
    // Downloaded Siri models must survive uninstalling: any still inside the install folder (older versions kept them
    // there) are moved to %LOCALAPPDATA%\MacDockModels. False if one could not be moved.
    static bool KeepModels(string dest)
    {
        try
        {
            string old = Path.Combine(dest, "ai"), keep = dest + "Models";
            if (!Directory.Exists(old)) return true;
            Directory.CreateDirectory(keep);
            foreach (string from in Directory.GetFileSystemEntries(old))
            {
                string to = Path.Combine(keep, Path.GetFileName(from));
                if (File.Exists(to) || Directory.Exists(to)) continue; // already kept
                if (Directory.Exists(from)) Directory.Move(from, to); else File.Move(from, to);
            }
            return true;
        }
        catch { return false; }
    }

    [STAThread]
    static int Main(string[] args)
    {
        string dest = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA"), "MacDock");
        bool silent = Array.IndexOf(args, "/S") >= 0;
        // "/extract <folder>": only unpacks the files there (no registry, task, shortcut or launch).
        if (args.Length == 2 && args[0] == "/extract") { Extract(Path.GetFullPath(args[1])); return 0; }
        if (Array.IndexOf(args, "/uninstall") >= 0)
        {
            string self = Assembly.GetExecutingAssembly().Location;
            if (Array.IndexOf(args, "/final") < 0)
            {
                if (!silent && MessageBox.Show("Remove MacDock? Your pins and settings in %APPDATA%\\MacDock and downloaded Siri models in %LOCALAPPDATA%\\MacDockModels are kept.", "MacDock Setup", MessageBoxButtons.OKCancel) != DialogResult.OK) return 1;
                // Run the removal from a temp copy so the install folder (and this exe) can be deleted normally: no cmd/timeout self-delete trick.
                string tmp = Path.Combine(Path.GetTempPath(), "MacDock-Uninstall.exe");
                File.Copy(self, tmp, true);
                Process.Start(new ProcessStartInfo(tmp, "/uninstall /final" + (silent ? " /S" : "")) { UseShellExecute = false });
                return 0;
            }
            string ex = Path.Combine(dest, "bin", "MacDock.exe");
            try { if (File.Exists(ex)) Process.Start(ex, "/restore").WaitForExit(5000); } catch { } // brings the Windows taskbar back
            foreach (var p in Process.GetProcessesByName("MacDock")) { try { p.Kill(); p.WaitForExit(3000); } catch { } }
            if (!KeepModels(dest)) { MessageBox.Show("MacDock was not removed: the downloaded Siri models could not be moved out of " + dest + ". Close programs using them and try again.", "MacDock Setup"); return 2; }
            if (!KeepUserData(dest)) { MessageBox.Show("MacDock was not removed: your files in " + dest + " could not be copied out. Close programs using them and try again.", "MacDock Setup"); return 2; }
            DeleteGuardTask();
            try { using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true)) k.DeleteValue("MacDock", false); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\MacDock", false); } catch { }
            try { using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\DirectX\UserGpuPreferences", true)) k.DeleteValue(ex, false); } catch { }
            try { File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "MacDock.lnk")); } catch { }
            for (int i = 0; i < 10 && Directory.Exists(dest); i++) { try { Directory.Delete(dest, true); } catch { Thread.Sleep(500); } }
            MoveFileEx(self, null, 4); // delete this temp copy at next restart
            return 0;
        }
        if (!silent && MessageBox.Show("Install MacDock for this user?\n\nNo admin rights needed. Installs to:\n" + dest, "MacDock Setup", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return 1;
        // A developer "live" install (flat layout, deployed by mac-dock\bi.ps1) must stay the only copy.
        if (File.Exists(Path.Combine(dest, "MacDock.exe")))
        {
            if (!silent) MessageBox.Show("A developer install already exists in " + dest + ".\nUpdate it with mac-dock\\bi.ps1 instead.", "MacDock Setup");
            return 1;
        }
        try
        {
            foreach (var p in Process.GetProcessesByName("MacDock")) { try { p.Kill(); p.WaitForExit(3000); } catch { } }
            DeleteGuardTask(); // older versions' 5-minute task: replaced by the one sign-in entry below
            Directory.CreateDirectory(dest);
            logFile =Path.Combine(dest, "install.log"); Log("install " + Assembly.GetExecutingAssembly().GetName().Version + " to " + dest + " (per-user, no admin)");
            Extract(dest);
            Log("extracted payload to " + dest);
            string exe = Path.Combine(dest, "bin", "MacDock.exe");
            File.Copy(Assembly.GetExecutingAssembly().Location, Path.Combine(dest, "Setup.exe"), true);
            Log("copied Setup.exe (the uninstaller)");
            // Start Menu shortcut
            Type sh = Type.GetTypeFromProgID("WScript.Shell"); object w = Activator.CreateInstance(sh);
            object lnk = sh.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, w, new object[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "MacDock.lnk") });
            Type lt = lnk.GetType();
            lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { exe });
            lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk, new object[] { Path.GetDirectoryName(exe) });
            lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
            Log("shortcut: Start Menu\\MacDock.lnk");
            // Settings > Apps > Installed apps entry (per-user)
            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\MacDock"))
            {
                k.SetValue("DisplayName", "MacDock"); k.SetValue("DisplayVersion", "3.4.0"); k.SetValue("Publisher", "GadgetCue");
                k.SetValue("DisplayIcon", exe); k.SetValue("InstallLocation", dest);
                k.SetValue("UninstallString", "\"" + Path.Combine(dest, "Setup.exe") + "\" /uninstall");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord); k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
            // Integrated GPU (power saving) for the dock, as Settings > System > Display > Graphics does.
            try { using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\DirectX\UserGpuPreferences")) { if (k.GetValue(exe) == null) k.SetValue(exe, "GpuPreference=1;"); } } catch { }
            // Start at login is opt-in. Silent installs keep an earlier choice and never enable it on their own.
            // The answer is stored for the app, which keeps its one sign-in entry (the Run value) only when it is 1.
            bool auto;
            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\MacDock"))
            {
                object prev = k.GetValue("AutostartChoice");
                auto = silent ? (prev is int && (int)prev == 1) : MessageBox.Show("Start MacDock automatically when you sign in?\n(You can change this later in MacDock settings.)", "MacDock Setup", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
                k.SetValue("AutostartChoice", auto ? 1 : 0, RegistryValueKind.DWord);
            }
            Log("start at sign-in: " + (auto ? "on" : "off"));
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) });
            Log("install complete");
            if (!silent) MessageBox.Show("MacDock is installed and running." + (auto ? " It starts when you sign in (toggle in Settings)." : ""), "MacDock Setup");
            return 0;
        }
        catch (Exception ex) { MessageBox.Show("Install failed: " + ex.Message, "MacDock Setup", MessageBoxButtons.OK, MessageBoxIcon.Error); return 2; }
    }
}

