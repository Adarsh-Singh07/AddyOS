// MacDock's own apps outside their windows: menu bar icons, and the Quick Look and Calculator pieces that had no
// Island card or widget yet. Data is the apps' own (DeskArt.Sums, Windows' recent files).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;

namespace MacDock
{
    static class AppSurfaces
    {
        public static readonly string[] BarIds = { "app-quicklook", "app-notes", "app-calculator", "app-reminders", "app-calendar", "app-activity" };

        public static bool Shown(string id)
        {
            switch (id)
            {
                case "app-quicklook": return QuickLook.Enabled;
                case "app-notes": return NotesApp.Enabled;
                case "app-calculator": return CalculatorApp.Enabled;
                case "app-reminders": return RemindersApp.Enabled;
                case "app-calendar": return CalendarApp.Enabled;
                default: return true;
            }
        }

        public static void Open(string id)
        {
            switch (id)
            {
                case "app-quicklook": PreviewLatest(); break;
                case "app-notes": NotesApp.OpenWindow(); break;
                case "app-calculator": CalculatorApp.OpenWindow(); break;
                case "app-reminders": RemindersApp.OpenWindow(); break;
                case "app-calendar": CalendarApp.OpenWindow(); break;
                default: TaskMgr.Open(0); break;
            }
        }

        // A recent-files shortcut, shown in Quick Look. Reading the shortcut's target is COM, so only on click.
        public static void Preview(string link)
        {
            try
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                string path = (string)shell.CreateShortcut(link).TargetPath;
                if (File.Exists(path) || Directory.Exists(path)) QuickLook.Show(path);
            }
            catch (Exception ex) { Program.Log("Quick Look recent: " + ex.Message); }
        }

        public static void PreviewLatest()
        {
            RecentFiles.Want();
            string[] links = RecentFiles.Links;
            if (links.Length > 0) { Preview(links[0]); return; }
            try
            {
                FileInfo f = new DirectoryInfo(Environment.GetFolderPath(Environment.SpecialFolder.Recent)).GetFiles("*.lnk").OrderByDescending(x => x.LastWriteTimeUtc).FirstOrDefault();
                if (f != null) Preview(f.FullName);
            }
            catch (Exception ex) { Program.Log("Quick Look recent: " + ex.Message); }
        }

        static bool tapeRead;

        // The newest sums, from this run or the app's saved tape.
        public static List<string> Sums()
        {
            if (!tapeRead)
            {
                tapeRead = true;
                try
                {
                    string tape = Path.Combine(AppPaths.DataDir, "calculator-history.txt");
                    if (DeskArt.Sums.Count == 0 && File.Exists(tape)) DeskArt.Sums.AddRange(File.ReadAllLines(tape).Take(8));
                }
                catch (Exception ex) { Program.Log("Calculator tape: " + ex.Message); }
            }
            return DeskArt.Sums;
        }
    }

    sealed partial class TopBar
    {
        void DrawAppItem(Graphics g, string id, ref float right)
        {
            if (!AppSurfaces.Shown(id)) return;
            right -= 16;
            SmoothingMode before = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            CcGlyphs.Draw(g, id.Substring(4) == "notes" ? "quicknote" : id.Substring(4), right + 8, BaseHeight / 2f, 0.72f, Color.White);
            g.SmoothingMode = before;
            AddHit(id, right - 5, 26, () => { ClosePanel(); AppSurfaces.Open(id); });
            right -= 11;
        }
    }

    sealed partial class IslandForm
    {
        void DrawQuickLookCard(IslandCardContext c, RectangleF r)
        {
            float s = c.Scale;
            RecentFiles.Want();
            CardHeader(c, r, "photo", "Quick Look", SysBlue);
            string[] files = RecentFiles.Links;
            if (files.Length == 0) { CardText(c, "No recent files", bodyFont, Secondary, r.Left + 18, r.Top + 36 * s, r.Width - 36, 20 * s); return; }
            float y = r.Top + 27 * s;
            for (int i = 0; i < files.Length; i++, y += 21 * s)
            {
                string link = files[i], name = Typography.Safe(Path.GetFileNameWithoutExtension(link));
                var hit = new Rectangle((int)r.Left + 12, (int)y, (int)r.Width - 24, (int)(21 * s));
                c.AddHit(hit, () => { ClosePanel(); AppSurfaces.Preview(link); });
                if (hit.Contains(c.Cursor))
                    using (var p = Layered.RoundedRect(hit, (int)(7 * s)))
                    using (var b = new SolidBrush(c.Fade(Color.FromArgb(38, 255, 255, 255)))) c.G.FillPath(b, p);
                CardText(c, name, Typography.FontFor(bodyFont, name), Color.White, r.Left + 18, y, r.Width - 36, 21 * s);
            }
        }

        void DrawCalculatorCard(IslandCardContext c, RectangleF r)
        {
            float s = c.Scale, y = r.Top + 27 * s;
            CardHeader(c, r, "converter", "Calculator", SysOrange);
            var hit = new Rectangle((int)r.Left + 12, (int)y, (int)r.Width - 24, (int)(63 * s));
            c.AddHit(hit, () => { ClosePanel(); CalculatorApp.OpenWindow(); });
            if (hit.Contains(c.Cursor))
                using (var p = Layered.RoundedRect(hit, (int)(10 * s)))
                using (var b = new SolidBrush(c.Fade(Color.FromArgb(38, 255, 255, 255)))) c.G.FillPath(b, p);
            List<string> sums = AppSurfaces.Sums();
            if (sums.Count == 0) CardText(c, "Open Calculator", bodyFont, Secondary, r.Left + 18, y + 20 * s, r.Width - 36, 20 * s);
            for (int i = 0; i < Math.Min(3, sums.Count); i++, y += 21 * s)
                CardText(c, sums[i], bodyFont, i == 0 ? Color.White : Secondary, r.Left + 18, y, r.Width - 36, 21 * s, StringAlignment.Far);
        }
    }

    static partial class DeskArt
    {
        static void QuickLookTile(Graphics g, RectangleF r, int size, List<KeyValuePair<RectangleF, Action>> hits)
        {
            RecentFiles.Want();
            string[] files = RecentFiles.Links;
            T(g, "Quick Look", 13, true, Blue, 16, 12, r.Width - 32, 18);
            if (files.Length == 0) { T(g, "No recent files", 12, false, Dim, 16, 40, r.Width - 32, 18); return; }
            float y = 38;
            for (int i = 0; i < files.Length; i++, y += 38)
            {
                string link = files[i];
                var row = new RectangleF(10, y, r.Width - 20, 32);
                Fill(g, Faint, row, 9);
                T(g, Typography.Safe(Path.GetFileNameWithoutExtension(link)), size == 0 ? 11 : 12, false, Ink, 18, y + 8, r.Width - 36, 18);
                Hit(hits, row, () => AppSurfaces.Preview(link));
            }
        }
    }
}
