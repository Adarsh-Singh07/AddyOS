// The Activity Monitor search caret, shared: a 2 px (DPI scaled) insertion bar that glides as you type and fades softly when idle.
// White in dark mode, the text colour in light mode. Call SearchCaret.Attach(textBox) once after the box is created.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MacDock
{
    internal sealed class SearchCaret
    {
        [DllImport("user32.dll")] static extern bool HideCaret(IntPtr h);
        [DllImport("user32.dll")] static extern bool GetCaretPos(out Point p);

        readonly TextBox box;
        readonly Panel bar = new Panel { Visible = false };
        readonly FrameTimer timer; // once per refresh of the monitor the box is on
        readonly Stopwatch step = Stopwatch.StartNew();
        readonly Stopwatch still = new Stopwatch();
        float x = -1;
        int target = -1;

        internal static void Attach(TextBox box) { if (box != null) new SearchCaret(box); }

        SearchCaret(TextBox b)
        {
            box = b;
            box.Controls.Add(bar);
            timer = new FrameTimer(box);
            timer.Tick += (s, a) => Tick();
            box.GotFocus += (s, a) => { target = -1; still.Restart(); timer.Start(); Tick(); };
            box.LostFocus += (s, a) => { timer.Stop(); bar.Visible = false; x = -1; };
            box.KeyDown += (s, a) => still.Restart();
            box.Disposed += (s, a) => timer.Dispose();
            if (box.Focused) { still.Restart(); timer.Start(); }
        }

        // Shared with drawn (not TextBox) fields, such as the emoji picker's: opacity s seconds after the last move,
        // and one frame of the glide towards the new place.
        internal static double Fade(double s) { return s < 0.5 ? 1 : Math.Max(0, Math.Min(1, 0.5 + 1.1 * Math.Cos((s - 0.5) * 2 * Math.PI / 1.1))); }
        internal static float Glide(float x, float to, double seconds)
        {
            if (x < 0 || Motion.Scale <= 0) return to;
            x += (to - x) * (float)(1 - Math.Pow(0.55, Math.Min(0.05, seconds) / 0.0156));
            return Math.Abs(to - x) < 0.5f ? to : x;
        }

        void Tick()
        {
            if (box.IsDisposed || !box.Focused) { bar.Visible = false; timer.Stop(); x = -1; return; }
            HideCaret(box.Handle); // Windows brings its own back after some edits
            Point p;
            if (box.SelectionLength > 0 || !GetCaretPos(out p)) { bar.Visible = false; return; }
            if (box.TextLength == 0 && !box.Multiline && box.TextAlign == HorizontalAlignment.Left) p.X = 1; // clearing by code can leave the system caret where the text ended
            if (p.X != target) { target = p.X; still.Restart(); }
            x = Glide(x, p.X, step.Elapsed.TotalSeconds);
            step.Restart();
            // solid while typing, then a soft fade out and back
            double a = Fade(still.Elapsed.TotalSeconds);
            Color on = Theme.Light ? box.ForeColor : Color.White, off = box.BackColor;
            Color c = Color.FromArgb((int)(off.R + (on.R - off.R) * a), (int)(off.G + (on.G - off.G) * a), (int)(off.B + (on.B - off.B) * a));
            if (bar.BackColor != c) bar.BackColor = c;
            bar.SetBounds((int)Math.Round(x), 0, Math.Max(2, (int)Math.Round(2 * box.DeviceDpi / 96f)), box.ClientSize.Height);
            bar.Visible = true;
        }
    }
}
