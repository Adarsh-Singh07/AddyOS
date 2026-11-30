// "MacDock.exe --island-bench <folder>\stack.txt": opens a separate island and swipes its Smart Stack through the real
// frame loop, flat then with depth (frame gaps and paint times), then saves pictures of both at fixed positions.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class IslandForm
    {
        int BenchStack(string outPath)
        {
            var lines = new List<string>();
            string dir = Path.GetDirectoryName(Path.GetFullPath(outPath));
            int tick = 0;
            depthForced = false;
            var t = new System.Windows.Forms.Timer { Interval = 600 };
            t.Tick += (s, e) =>
            {
                try
                {
                    tick++;
                    mode = Mode.Panel; lastHover = DateTime.Now.AddSeconds(30);
                    if (tick == 1) { SelectTab(0); Wake(); return; }
                    if (tick < 5) return;
                    if (tick == 5 || tick == 27) { moves = new SortedDictionary<string, List<double>>(); return; }
                    if (tick < 26 || tick > 27 && tick < 48) { StackGo(tick % 2 == 0 ? 1 : -1); lastHover = DateTime.Now.AddSeconds(30); return; } // StackGo restarts the close timer
                    string way = depthForced == true ? "depth" : "flat";
                    foreach (var kv in moves) if (kv.Key.Contains("gap") || kv.Key.Contains("paint")) lines.Add(BenchStats(way + " " + kv.Key, kv.Value));
                    moves = null;
                    if (tick == 26) { depthForced = true; return; }
                    t.Stop();
                    StackShots(dir, lines);
                    lines.Add("panel " + (int)curW + "x" + (int)curH + " scale " + IslandCfg.Scale.ToString("0.00") + ", refresh " + (vsyncDt * 1000).ToString("0.00") + " ms");
                    File.WriteAllLines(outPath, lines.ToArray());
                    Application.Exit();
                }
                catch (Exception ex) { t.Stop(); lines.Add(ex.ToString()); File.WriteAllLines(outPath, lines.ToArray()); Application.Exit(); }
            };
            t.Start();
            Application.Run(this);
            return 0;
        }

        void StackShots(string dir, List<string> lines)
        {
            List<IIslandCard> l = drawnCards;
            if (l == null || l.Count < 2) { lines.Add("no cards to capture"); return; }
            float us = IslandCfg.Scale;
            Rectangle area = Rectangle.Ceiling(new RectangleF(stackPill.Left * us, stackArea.Top * us, stackPill.Width * us, stackArea.Height * us));
            area.Intersect(new Rectangle(0, 0, surface.Width, surface.Height));
            noPresent = true;
            foreach (bool depth in new[] { false, true })
            {
                depthForced = depth;
                string way = depth ? "depth" : "flat";
                var cost = new List<double>();
                for (int n = 0; n <= 200; n++) { stackPos.Value = n / 200.0; PaintStackRow(); cost.Add(frameCost * 1000); }
                lines.Add(BenchStats(way + " paint, 201 positions", cost));
                foreach (int at in new[] { 0, 25, 50, 75 })
                {
                    stackPos.Value = at / 100.0; PaintStackRow();
                    using (Bitmap b = surface.Bitmap.Clone(area, PixelFormat.Format32bppPArgb)) b.Save(Path.Combine(dir, "stack-" + way + "-" + at + ".png"));
                }
            }
            // At rest both ways must give the very same pixels.
            var rest = new List<Bitmap>();
            foreach (bool depth in new[] { false, true }) { depthForced = depth; stackPos.Value = 1; PaintStackRow(); rest.Add(surface.Bitmap.Clone(area, PixelFormat.Format32bppPArgb)); }
            int differ = 0;
            for (int y = 0; y < area.Height; y++) for (int x = 0; x < area.Width; x++) if (rest[0].GetPixel(x, y) != rest[1].GetPixel(x, y)) differ++;
            lines.Add("pixels differing at rest, flat vs depth: " + differ);
            noPresent = false;
        }
    }
}
