// The widget gallery's open and close: a quick spring that fades and grows from the point that was clicked, run by
// the compositor (FanGpu.cs) at the screen's refresh rate. The processor path in DesktopWidgetsGallery.cs is the fallback.

using System;
using System.Diagnostics;
using System.Drawing;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using Windows.UI.Composition;

namespace MacDock
{
    sealed partial class DeskGallery
    {
        const double OpenMs = 300, CloseMs = 200;
        FanGpu gpu;
        PointF origin; // window pixels

        // A critically damped spring, 0 to 1: fast start, soft landing, no overshoot.
        static double Curve(double u) { return (1 - Math.Exp(-9 * u) * (1 + 9 * u)) / (1 - Math.Exp(-9) * 10); }

        static void Later(int ms, Action work)
        {
            var t = new System.Windows.Forms.Timer { Interval = ms };
            t.Tick += (o, e) => { t.Dispose(); work(); };
            t.Start();
        }

        void Drop() { if (gpu != null) { gpu.Release(); gpu = null; } }

        [MethodImpl(MethodImplOptions.NoInlining)]
        bool Glide(bool back, Action done)
        {
            var cost = Stopwatch.StartNew();
            gpu = FanGpu.Take();
            if (gpu == null) return false;
            SpriteVisual v = gpu.Compositor.CreateSpriteVisual();
            v.Brush = gpu.Upload(surface.Bitmap);
            var linear = gpu.Compositor.CreateLinearEasingFunction();
            var at = gpu.Compositor.CreateVector3KeyFrameAnimation();
            var size = gpu.Compositor.CreateVector2KeyFrameAnimation();
            var seen = gpu.Compositor.CreateScalarKeyFrameAnimation();
            const int Samples = 40;
            for (int n = 0; n <= Samples; n++)
            {
                float t = n / (float)Samples;
                float p = (float)(back ? 1 - Curve(t) : Curve(t)), k = 0.86f + 0.14f * p, alpha = Math.Min(1, p * 1.6f);
                var o = new Vector3(origin.X * (1 - k), origin.Y * (1 - k), 0);
                var z = new Vector2(Width * k, Height * k);
                if (n == 0) { v.Offset = o; v.Size = z; v.Opacity = alpha; }
                at.InsertKeyFrame(t, o, linear); size.InsertKeyFrame(t, z, linear); seen.InsertKeyFrame(t, alpha, linear);
            }
            at.Duration = size.Duration = seen.Duration = TimeSpan.FromMilliseconds(back ? CloseMs : OpenMs);
            gpu.Root.Children.InsertAtTop(v);
            v.StartAnimation("Offset", at); v.StartAnimation("Size", size); v.StartAnimation("Opacity", seen);
            gpu.Show(Bounds);
            Program.Log("Widget gallery " + (back ? "close" : "open") + " started in " + cost.Elapsed.TotalMilliseconds.ToString("0.0") + " ms (compositor animation)");
            Later((int)(back ? CloseMs : OpenMs) + 30, () => { if (!IsDisposed) done(); });
            return true;
        }
    }
}
