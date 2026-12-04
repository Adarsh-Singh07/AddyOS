// The menu bar's recording indicator: pause / resume, and a red pill with the elapsed time that stops.

using System.Drawing;
using System.Drawing.Drawing2D;

namespace MacDock
{
    sealed partial class TopBar
    {
        void DrawRecordingItem(Graphics g, ref float right)
        {
            string time = ScreenCapture.RecClock;
            bool held = ScreenCapture.RecPaused;
            float w = g.MeasureString(time, badgeFont).Width + 30;
            right -= w;
            var pill = new RectangleF(right, 5, w, 19);
            using (GraphicsPath p = Layered.RoundedRect(pill, 9.5f))
            using (var fill = new SolidBrush(held ? Color.FromArgb(255, 196, 140, 0) : Color.FromArgb(255, 255, 59, 48)))
                g.FillPath(fill, p);
            g.FillRectangle(Brushes.White, right + 8, 11, 7, 7);
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawStringAA(time, badgeFont, Brushes.White, new RectangleF(right + 16, pill.Y, w - 18, pill.Height), sf);
            AddHit("screenrecord", right - 3, w + 6, () => { ClosePanel(); ScreenCapture.StopRecording(); Redraw(); });
            right -= 22;
            if (held)
                using (var b = new SolidBrush(Color.White))
                    g.FillPolygon(b, new[] { new PointF(right + 4, 9), new PointF(right + 14, 14.5f), new PointF(right + 4, 20) });
            else { g.FillRectangle(Brushes.White, right + 4, 9, 3, 11); g.FillRectangle(Brushes.White, right + 10, 9, 3, 11); }
            AddHit("screenpause", right - 3, 22, () => { ScreenCapture.PauseRecording(); Redraw(); });
            right -= 12;
        }
    }
}
