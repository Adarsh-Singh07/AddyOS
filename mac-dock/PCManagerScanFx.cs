// What a scan looks like while it runs: the status line, a count that moves on every two seconds, and a short
// fade for the results. Nothing animates while a scan runs: the window draws on the dock's own thread.

using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class PCManagerApp
    {
        readonly Stopwatch fx = Stopwatch.StartNew();
        double seenShown, seenAt;
        const double FadeIn = 0.35;

        bool Scanning { get { return disk != null && !disk.Done && !disk.Cancel; } }
        bool Waiting { get { return Visible && WindowState != FormWindowState.Minimized && (working || page == 1 && Scanning || page == 11 && Mapping); } }

        // eased towards the real count, never past it
        string SeenText()
        {
            double now = fx.Elapsed.TotalSeconds, k = 1 - Math.Exp(-Math.Min(0.1, now - seenAt) * 6);
            seenAt = now;
            seenShown += (disk.Seen - seenShown) * k;
            return ((long)Math.Round(seenShown)).ToString("N0");
        }

        // over a result row that has just arrived
        void Veil(Graphics g, Rectangle row)
        {
            double t = donut.IsRunning ? donut.Elapsed.TotalSeconds / FadeIn : 1;
            if (t >= 1) return;
            using (var b = new SolidBrush(Color.FromArgb((int)(255 * (1 - t) * (1 - t)), Back))) g.FillRectangle(b, row.X, row.Y, row.Width + 1, row.Height + 1);
        }
    }
}
