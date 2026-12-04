// The expanded (large) Island views of MacDock's own apps, after their macOS widgets: Calculator (keypad and tape),
// Quick Look (recent files), Activity Monitor (CPU, memory, network and disk graphs with the top processes) and
// PC Manager (memory, drives, startup apps). Data and actions are the apps' own (DeskArt.Sums, RecentFiles, ActivityData,
// ProcessList, PcData). Registered from the static constructor, so no other file lists them. Written for C# 5.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class IslandSheet
    {
        static IslandSheet()
        {
            views["calculator"] = () => new IslandForm.CalculatorView();
            views["quicklook"] = () => new IslandForm.QuickLookView();
            views["activitymon"] = () => new IslandForm.ActivityMonitorView();
            views["pcmanager"] = () => new IslandForm.PcSheetView();
        }
    }

    sealed partial class IslandForm
    {
        // A macOS card: rounded rectangle, the card's faint fill, title left and value right.
        static void CardBox(IslandSheet S, Graphics g, RectangleF r, int a)
        {
            S.Round(g, r, 12 * S.Ds, S.Fill(a));
        }

        // ---------- Calculator ----------

        internal sealed class CalculatorView : SheetView
        {
            static readonly string[] Pad = { "C", "(", ")", "÷", "7", "8", "9", "×", "4", "5", "6", "−", "1", "2", "3", "+", "0", ".", "%", "=" };
            string expr = "";

            public override string Title { get { return "Calculator"; } }
            public override string Symbol { get { return "converter"; } }
            public override Color Tint { get { return SysOrange; } }
            public override bool StaysOpen { get { return false; } }

            string Answer()
            {
                if (expr.Length == 0) return "0";
                double plain;
                if (double.TryParse(expr, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out plain)) return expr;
                string note;
                return IslandCalc.Evaluate(expr, out note);
            }

            void Press(string k)
            {
                if (k == "C") expr = "";
                else if (k == "Del") expr = expr.Length > 0 ? expr.Substring(0, expr.Length - 1) : "";
                else if (k == "=")
                {
                    string v = expr.Length == 0 ? null : Answer();
                    if (v == null) return;
                    if (v != expr) { DeskArt.Sums.Insert(0, expr + " = " + v); if (DeskArt.Sums.Count > 8) DeskArt.Sums.RemoveAt(8); }
                    expr = v.Replace(",", "");
                }
                else if (expr.Length < 40) expr += k;
                S.Changed();
            }

            public override void Typed(char c)
            {
                if ("0123456789.()+-*/%".IndexOf(c) < 0) return;
                Press(c == '*' ? "×" : c == '/' ? "÷" : c == '-' ? "−" : c.ToString());
            }

            public override bool Key(Keys key)
            {
                if (key == Keys.Back) { Press("Del"); return true; }
                if (key == Keys.Enter) { Press("="); return true; }
                return false;
            }

            public override void Draw(Graphics g, RectangleF p, int a)
            {
                float s = S.Ds, x = p.Left + 18, w = p.Width - 36, y = p.Top + 4 * s;
                string v = Answer();
                S.Say(g, expr.Length == 0 ? " " : expr, S.Caption, S.Gray(a), new RectangleF(x, y, w, 20 * s), StringAlignment.Far);
                S.Say(g, v ?? "…", S.Huge, S.White(a), new RectangleF(x, y + 18 * s, w, 50 * s), StringAlignment.Far);
                y += 76 * s;

                float gap = 7 * s, kw = (w - gap * 3) / 4, kh = 36 * s;
                for (int n = 0; n < Pad.Length; n++)
                {
                    string k = Pad[n];
                    var b = new RectangleF(x + (n % 4) * (kw + gap), y + (n / 4) * (kh + gap), kw, kh);
                    bool op = n % 4 == 3;
                    Color fill = op ? SysOrange : n < 3 ? Color.FromArgb(110, 160, 160, 170) : Color.FromArgb(64, 255, 255, 255);
                    if (!PressFx.On && b.Contains(S.Pointer)) fill = Color.FromArgb(Math.Min(255, fill.A + 40), fill);
                    S.Round(g, b, kh / 2, IslandSheet.A(fill, a));
                    S.Say(g, k, S.TitleFont, S.White(a), b, StringAlignment.Center);
                    S.AddRoundHit(Rectangle.Round(b), () => Press(k));
                }
                y += 5 * (kh + gap) + 6 * s;

                // The tape: the app's own sums, newest first; a tap puts the result back on the keypad.
                List<string> sums = AppSurfaces.Sums();
                S.Say(g, "History", S.Row, S.White(a), new RectangleF(x, y, w / 2, 20 * s));
                if (sums.Count > 0) S.Button(g, new RectangleF(x + w - 56 * s, y, 56 * s, 22 * s), "Clear", SysOrange, a, () => { DeskArt.Sums.Clear(); S.Changed(); });
                y += 24 * s;
                if (sums.Count == 0) { S.Say(g, "No sums yet", S.Caption, S.Gray(a), new RectangleF(x, y, w, 20 * s)); return; }
                for (int i = 0; i < sums.Count && y + 26 * s <= p.Bottom - 4 * s; i++, y += 28 * s)
                {
                    string[] part = sums[i].Split(new[] { " = " }, StringSplitOptions.None);
                    string result = part.Length > 1 ? part[1] : sums[i];
                    var r = new RectangleF(x, y, w, 26 * s);
                    SheetRow(S, g, r, part[0], part.Length > 1 ? part[1] : null, a, () => { expr = result.Replace(",", ""); S.Changed(); });
                }
            }
        }

        // ---------- Quick Look ----------

        internal sealed class QuickLookView : SheetView
        {
            public override string Title { get { return "Quick Look"; } }
            public override string Symbol { get { return "photo"; } }
            public override Color Tint { get { return SysBlue; } }
            public override int RefreshMs { get { return 1000; } }
            public override void Opened() { RecentFiles.Want(); }

            static string Target(string link)
            {
                try
                {
                    dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                    return (string)shell.CreateShortcut(link).TargetPath;
                }
                catch (Exception e) { Program.Log("Quick Look target: " + e.Message); return null; }
            }

            void Reveal(string link)
            {
                string target = Target(link);
                if (string.IsNullOrEmpty(target)) return;
                try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + target + "\""); S.Dismiss(false); }
                catch (Exception e) { Program.Log("Quick Look show: " + e.Message); }
            }

            public override void Draw(Graphics g, RectangleF p, int a)
            {
                RecentFiles.Want();
                string[] list = RecentFiles.Links;
                if (list.Length == 0) { S.Empty(g, p, "No recent files", a); return; }
                float s = S.Ds, left = p.Left + 18, w = p.Width - 36;
                var area = new RectangleF(left, p.Top + 4 * s, w, p.Height - 14 * s);
                var state = g.Save();
                g.SetClip(area, CombineMode.Intersect);
                float y = area.Top - S.Scroll;
                foreach (string each in list)
                {
                    string link = each;
                    var r = new RectangleF(left, y, w, 34 * s);
                    y += 38 * s;
                    if (r.Bottom < area.Top || r.Top > area.Bottom) continue;
                    var show = new RectangleF(r.Right - 58 * s, r.Top + 5 * s, 52 * s, 24 * s);
                    SheetRow(S, g, r, "", null, a, () => S.CloseThen(() => AppSurfaces.Preview(link)));
                    S.Say(g, Typography.Safe(Path.GetFileNameWithoutExtension(link)), S.Row, S.White(a), new RectangleF(r.Left + 12, r.Top, r.Width - 80 * s, r.Height));
                    if (show.Top >= area.Top && show.Bottom <= area.Bottom) S.Button(g, show, "Show", SysBlue, a, () => Reveal(link));
                }
                S.ScrollLimit(list.Length * 38 * s - area.Height);
                g.Restore(state);
            }
        }

        // ---------- Activity Monitor ----------

        internal sealed class ActivityMonitorView : SheetView
        {
            readonly Dictionary<int, long> before = new Dictionary<int, long>();
            long beforeAt = DateTime.UtcNow.Ticks;
            volatile List<ProcRow> top;
            int reading;
            long next;

            public override string Title { get { return "Activity Monitor"; } }
            public override string Symbol { get { return "gauge"; } }
            public override Color Tint { get { return SysBlue; } }
            public override int RefreshMs { get { return 1000; } }

            // The process list takes a moment: off the UI thread, every two seconds while the view is open.
            void ReadProcesses()
            {
                if (Environment.TickCount < Interlocked.Read(ref next) || Interlocked.Exchange(ref reading, 1) == 1) return;
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        List<ProcRow> rows = ProcessList.Read(before, ref beforeAt);
                        top = rows.OrderByDescending(r => r.Cpu).ThenByDescending(r => r.Memory).Take(8).ToList();
                    }
                    catch (Exception e) { Program.Log("Island activity monitor: " + e.Message); }
                    finally { Interlocked.Exchange(ref next, Environment.TickCount + 2000L); reading = 0; }
                });
            }

            static string Rate(float bytes)
            {
                if (bytes >= 1048576) return (bytes / 1048576).ToString("0.0") + " MB/s";
                if (bytes >= 1024) return (bytes / 1024).ToString("0") + " KB/s";
                return ((int)bytes) + " B/s";
            }

            // A rolling graph: one or two series stacked, filled under the line, scaled to "max".
            void Graph(Graphics g, RectangleF r, string name, string value, float[] a1, Color c1, float[] a2, Color c2, float max, bool stacked, int a)
            {
                float s = S.Ds;
                CardBox(S, g, r, a);
                S.Say(g, name, S.Small, S.Gray(a), new RectangleF(r.Left + 10 * s, r.Top + 4 * s, r.Width / 2, 16 * s));
                S.Say(g, value, S.Row, S.White(a), new RectangleF(r.Left, r.Top + 4 * s, r.Width - 10 * s, 16 * s), StringAlignment.Far);
                var plot = new RectangleF(r.Left + 8 * s, r.Top + 24 * s, r.Width - 16 * s, r.Height - 32 * s);
                var state = g.Save();
                using (GraphicsPath clip = Layered.RoundedRect(plot, 6 * s)) g.SetClip(clip, CombineMode.Intersect);
                int n = a1.Length;
                for (int pass = 0; pass < (a2 == null ? 1 : 2); pass++)
                {
                    float[] top = pass == 0 ? a1 : a2, under = pass == 1 && stacked ? a1 : null;
                    Color c = pass == 0 ? c1 : c2;
                    var pts = new List<PointF>();
                    for (int i = 0; i < n; i++)
                    {
                        float v = top[i] + (under == null ? 0 : under[i]);
                        pts.Add(new PointF(plot.Left + plot.Width * i / (n - 1), plot.Bottom - plot.Height * Math.Min(1, v / max)));
                    }
                    using (var path = new GraphicsPath())
                    {
                        path.AddLines(pts.ToArray());
                        path.AddLine(plot.Right, pts[n - 1].Y, plot.Right, plot.Bottom);
                        path.AddLine(plot.Right, plot.Bottom, plot.Left, plot.Bottom);
                        path.CloseFigure();
                        using (var b = new SolidBrush(IslandSheet.A(Color.FromArgb(110, c), a))) g.FillPath(b, path);
                    }
                    using (var pen = new Pen(IslandSheet.A(c, a), 1.4f * s)) g.DrawLines(pen, pts.ToArray());
                }
                g.Restore(state);
            }

            public override void Draw(Graphics g, RectangleF p, int a)
            {
                ActivityData.Sample();
                ReadProcesses();
                float s = S.Ds, x = p.Left + 18, w = p.Width - 36, y = p.Top + 4 * s, gap = 8 * s, gw = (w - gap) / 2, gh = 74 * s;
                int last = ActivityData.Points - 1;
                float cpu = ActivityData.User[last] + ActivityData.Sys[last];
                float netMax = Math.Max(65536, Math.Max(ActivityData.Down.Max(), ActivityData.Up.Max()));
                float diskMax = Math.Max(1048576, Math.Max(ActivityData.Read.Max(), ActivityData.Write.Max()));
                Graph(g, new RectangleF(x, y, gw, gh), "CPU", (int)Math.Round(cpu * 100) + "%", ActivityData.Sys, SysRed, ActivityData.User, SysBlue, 1, true, a);
                Graph(g, new RectangleF(x + gw + gap, y, gw, gh), "MEMORY", (int)Math.Round(ActivityData.Mem[last] * 100) + "%", ActivityData.Mem, SysGreen, null, Color.Empty, 1, false, a);
                y += gh + gap;
                Graph(g, new RectangleF(x, y, gw, gh), "NETWORK", "↓ " + Rate(ActivityData.Down[last]), ActivityData.Down, SysBlue, ActivityData.Up, SysRed, netMax, false, a);
                Graph(g, new RectangleF(x + gw + gap, y, gw, gh), "DISK", ActivityData.DiskMissing ? "n/a" : "R " + Rate(ActivityData.Read[last]), ActivityData.Read, SysOrange, ActivityData.Write, SysTeal, diskMax, false, a);
                y += gh + 10 * s;

                S.Say(g, "Top processes", S.Row, S.White(a), new RectangleF(x, y, w / 2, 20 * s));
                S.Say(g, "CPU        Memory", S.Small, S.Gray(a), new RectangleF(x, y, w - 8 * s, 20 * s), StringAlignment.Far);
                y += 24 * s;
                List<ProcRow> rows = top;
                if (rows == null) S.Say(g, "Reading processes…", S.Caption, S.Gray(a), new RectangleF(x, y, w, 20 * s));
                else
                    foreach (ProcRow row in rows)
                    {
                        if (y + 26 * s > p.Bottom - 40 * s) break;
                        var r = new RectangleF(x, y, w, 24 * s);
                        S.Round(g, r, 8 * s, S.Fill(a));
                        S.Say(g, row.Name, S.Caption, S.White(a), new RectangleF(r.Left + 10 * s, r.Top, r.Width * 0.5f, r.Height));
                        S.Say(g, ((int)Math.Round(row.Cpu * 100)) + "%", S.Caption, S.Gray(a), new RectangleF(r.Left, r.Top, r.Width - 80 * s, r.Height), StringAlignment.Far);
                        S.Say(g, StorageInfo.Size(row.Memory), S.Caption, S.Gray(a), new RectangleF(r.Left, r.Top, r.Width - 10 * s, r.Height), StringAlignment.Far);
                        y += 27 * s;
                    }
                S.Button(g, new RectangleF(x, p.Bottom - 36 * s, w, 28 * s), "Open Activity Monitor", SysBlue, a, () => S.CloseThen(() => TaskMgr.Open(0)));
            }
        }

        // ---------- PC Manager ----------

        internal sealed class PcSheetView : SheetView
        {
            volatile List<PcStartup> startup;

            public override string Title { get { return "PC Manager"; } }
            public override string Symbol { get { return "drive"; } }
            public override Color Tint { get { return SysBlue; } }
            public override int RefreshMs { get { return 1000; } }

            public override void Opened()
            {
                Volumes.Want();
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try { startup = PcData.Startup().Where(x => !x.Machine).Take(5).ToList(); }
                    catch (Exception e) { Program.Log("Island PC Manager startup: " + e.Message); startup = new List<PcStartup>(); }
                });
            }

            void Meter(Graphics g, float x, float y, float w, string name, string value, float fraction, Color color, int a)
            {
                float s = S.Ds;
                S.Say(g, name, S.Row, S.White(a), new RectangleF(x, y, w, 20 * s));
                S.Say(g, value, S.Caption, S.Gray(a), new RectangleF(x, y, w, 20 * s), StringAlignment.Far);
                S.Slider(g, new RectangleF(x, y + 24 * s, w, 6 * s), fraction, color, a, null);
            }

            public override void Draw(Graphics g, RectangleF p, int a)
            {
                float s = S.Ds, x = p.Left + 18, w = p.Width - 36, y = p.Top + 4 * s;
                int load; string memory, storage; double disk;
                PcGlance.Read(out load, out memory, out disk, out storage);
                Meter(g, x, y, w, "Memory " + load + "%", memory, load / 100f, load > 85 ? SysOrange : SysBlue, a); y += 42 * s;
                Meter(g, x, y, w, "Storage " + (int)Math.Round(disk * 100) + "%", storage, (float)disk, disk > 0.9 ? SysOrange : SysTeal, a); y += 42 * s;
                foreach (VolumeRow v in Volumes.Rows.Where(d => !d.System).Take(2))
                {
                    Meter(g, x, y, w, v.Title, StorageInfo.Size(v.Free) + " free", (float)v.Fraction, SysTeal, a);
                    y += 42 * s;
                }

                float half = (w - 10 * s) / 2;
                S.Button(g, new RectangleF(x, y, half, 30 * s), "Free Up Memory", SysGreen, a, () => { PcGlance.FreeUp(); S.Changed(); });
                S.Button(g, new RectangleF(x + half + 10 * s, y, half, 30 * s), "Boost", SysBlue, a, () => S.CloseThen(PCManagerApp.OpenWindow));
                y += 42 * s;

                // Startup apps of the signed-in account: a switch each, the same one Task Manager flips.
                S.Say(g, "Startup apps", S.Row, S.White(a), new RectangleF(x, y, w, 20 * s));
                y += 24 * s;
                List<PcStartup> items = startup;
                if (items == null) { S.Say(g, "Reading…", S.Caption, S.Gray(a), new RectangleF(x, y, w, 20 * s)); return; }
                if (items.Count == 0) { S.Say(g, "No startup apps", S.Caption, S.Gray(a), new RectangleF(x, y, w, 20 * s)); return; }
                foreach (PcStartup item in items)
                {
                    if (y + 26 * s > p.Bottom - 36 * s) break;
                    PcStartup it = item;
                    var r = new RectangleF(x, y, w, 26 * s);
                    S.Round(g, r, 9 * s, S.Fill(a));
                    S.Say(g, it.Name, S.Caption, S.White(a), new RectangleF(r.Left + 10 * s, r.Top, r.Width - 64 * s, r.Height));
                    var track = new RectangleF(r.Right - 42 * s, r.Top + 4 * s, 32 * s, 18 * s);
                    S.Round(g, track, 9 * s, it.Enabled ? IslandSheet.A(SysGreen, a) : IslandSheet.A(Color.FromArgb(60, 255, 255, 255), a));
                    float knob = 14 * s;
                    S.Round(g, new RectangleF(it.Enabled ? track.Right - knob - 2 * s : track.Left + 2 * s, track.Top + 2 * s, knob, knob), knob / 2, S.White(a));
                    S.AddRoundHit(Rectangle.Round(track), () =>
                    {
                        try { PcData.SetStartup(it, !it.Enabled); it.Enabled = !it.Enabled; }
                        catch (Exception e) { Program.Log("Island PC Manager startup switch: " + e.Message); }
                        S.Changed();
                    });
                    y += 29 * s;
                }
            }
        }
    }
}
