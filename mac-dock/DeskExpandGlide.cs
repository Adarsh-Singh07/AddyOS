// The expand / collapse motion on the compositor: the blur, a rounded clip, the tile's picture and the large view are
// visuals animated by Windows at the screen's refresh rate; nothing is redrawn or moved by MacDock while it runs.
// The blur is in the first frame. DeskExpand.Frame is the processor fallback.

using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.CompilerServices;

namespace MacDock
{
    sealed partial class DeskExpand
    {
        FanGpu gpu;

        void Drop() { if (gpu != null) { gpu.Release(); gpu = null; } }

        [MethodImpl(MethodImplOptions.NoInlining)]
        bool Glide(bool back)
        {
            var cost = Stopwatch.StartNew();
            gpu = FanGpu.Take();
            if (gpu == null) return false;
            double length = back ? CloseMs : OpenMs;
            DeskGlide.Run(gpu, from.Bounds, from.Picture, DeskArt.Radius * from.Zoom, Bounds, surface.Bitmap, DeskArt.PanelRadius * scale, back);
            FanGpu g = gpu;
            int ms = (int)length + DeskGlide.Start;
            // the graphics window takes over from the tile (or from this view); at the end it hands to the other one
            Later(DeskGlide.Lead, () => { if (gpu == g) DeskGlide.Swap(g, true, back ? (System.Windows.Forms.Control)this : from); });
            if (back)
            {
                Later(ms + 16, () => DeskGlide.Swap(g, false, from));
                Later(ms + 66, Close);
            }
            else Later(ms + 16, () => { if (gpu == g) Settle(); });
            Program.Log("Widget " + item.Type + (back ? " collapse" : " expand") + " on the compositor, started in " + cost.Elapsed.TotalMilliseconds.ToString("0.0") + " ms");
            return true;
        }

        void Later(int ms, Action work)
        {
            var t = new System.Windows.Forms.Timer { Interval = ms };
            t.Tick += (o, e) => { t.Dispose(); if (!IsDisposed) work(); };
            t.Start();
        }
    }
}
