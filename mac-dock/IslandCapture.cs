// Screenshot and screen recording from the island, with a live recording timer in the idle pill.
// Recording is ScreenCapture (Capture.cs); screenshot actions are in IslandShots.cs. Setting (dock.txt): island-capture.

using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class IslandForm
    {
        static bool CaptureOn { get { return SetCfg.GetBool("island-capture", true); } }
        bool wasRecording;
        double RecSeconds { get { return ScreenCapture.RecElapsed.TotalSeconds; } }
        static string Clock0(double secs) { int s = (int)secs; return (s / 60) + ":" + (s % 60).ToString("00"); }

        void TrackRecording()
        {
            bool on = ScreenCapture.Recording;
            if (on == wasRecording) return;
            wasRecording = on;
            Wake();
        }

        // Closes the panel first so the capture shows the desktop, not the open island.
        void AfterClose(Action what)
        {
            ClosePanel();
            var t = new Timer { Interval = 600 };
            t.Tick += (s, e) => { t.Stop(); t.Dispose(); try { what(); } catch (Exception ex) { Program.Log("Island capture: " + ex.Message); } };
            t.Start();
        }


        // Compact pill while recording: pulsing red dot and the elapsed time.
        void DrawRecPill(Graphics g, RectangleF pill, int alpha)
        {
            float cy = pill.Top + pill.Height / 2f;
            int left = ScreenCapture.CountdownLeft;
            if (left > 0)
            {
                Color yellow = A(Color.FromArgb(255, 214, 10), alpha);
                IslandSharp.Cc(g, "shot", pill.Left + 15, cy, 0.7f, yellow);
                using (var b = new SolidBrush(yellow))
                using (var sf = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
                    g.DrawStringAA(left + " s", nameFont, b, new RectangleF(pill.Left + 22, pill.Top, pill.Width - 33, pill.Height), sf);
                return;
            }
            bool held = ScreenCapture.RecPaused;
            Color red = held ? Color.FromArgb(255, 214, 10) : Color.FromArgb(255, 69, 58);
            loopDrawn = true;
            float pulse = held ? 1f : 0.7f + 0.3f * (float)Math.Sin(IslandTime.Now / 0.3);
            using (var b = new SolidBrush(A(red, (int)(alpha * pulse))))
                if (held) { g.FillRectangle(b, pill.Left + 11, cy - 5, 3, 10); g.FillRectangle(b, pill.Left + 16, cy - 5, 3, 10); }
                else g.FillEllipse(b, pill.Left + 10, cy - 4.5f, 9, 9);
            using (var b = new SolidBrush(A(red, alpha)))
            using (var sf = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawStringAA(Clock0(RecSeconds), nameFont, b, new RectangleF(pill.Left + 22, pill.Top, pill.Width - 33, pill.Height), sf);
        }
    }
}
