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
        const double OpenMs = 340, CloseMs = 220;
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

        // The panel and its blur are one thing on the compositor, so the blur is there from the first picture and moves
        // and fades with it. The real window is drawn beforehand and swapped in by show and hide only.
        [MethodImpl(MethodImplOptions.NoInlining)]
        bool Glide(bool back, Action done)
        {
            var cost = Stopwatch.StartNew();
            gpu = FanGpu.Take();
            if (gpu == null) return false;
            Compositor c = gpu.Compositor;
            ContainerVisual holder = c.CreateContainerVisual();
            holder.Size = new Vector2(Width, Height);
            holder.CenterPoint = new Vector3(origin.X, origin.Y, 0);
            CompositionRoundedRectangleGeometry shape = c.CreateRoundedRectangleGeometry();
            shape.Size = holder.Size; shape.CornerRadius = new Vector2(DeskArt.PanelRadius * scale, DeskArt.PanelRadius * scale);
            holder.Clip = c.CreateGeometricClip(shape);
            SpriteVisual blur = null;
            if (LiveBlur.On) { blur = c.CreateSpriteVisual(); blur.Size = holder.Size; blur.Brush = gpu.Backdrop(); holder.Children.InsertAtTop(blur); }
            SpriteVisual v = c.CreateSpriteVisual(); v.Size = holder.Size; v.Brush = gpu.Upload(surface.Bitmap);
            holder.Children.InsertAtTop(v);
            var linear = c.CreateLinearEasingFunction();
            var size = c.CreateVector3KeyFrameAnimation();
            var seen = c.CreateScalarKeyFrameAnimation();
            var glass = c.CreateScalarKeyFrameAnimation();
            const int Samples = 90;
            for (int n = 0; n <= Samples; n++)
            {
                float t = n / (float)Samples;
                float p = (float)(back ? 1 - Curve(t) : Curve(t)), k = 0.86f + 0.14f * p, alpha = Math.Min(1, p * 2.2f), frost = back ? Math.Min(1, p * 4) : 1; // the blur is whole from the first picture
                if (n == 0) { holder.Scale = new Vector3(k, k, 1); v.Opacity = alpha; if (blur != null) blur.Opacity = frost; }
                size.InsertKeyFrame(t, new Vector3(k, k, 1), linear); seen.InsertKeyFrame(t, alpha, linear); glass.InsertKeyFrame(t, frost, linear);
            }
            size.Duration = seen.Duration = glass.Duration = TimeSpan.FromMilliseconds(back ? CloseMs : OpenMs);
            size.DelayTime = seen.DelayTime = glass.DelayTime = TimeSpan.FromMilliseconds(DeskGlide.Start);
            gpu.Root.Children.InsertAtTop(holder);
            holder.StartAnimation("Scale", size); v.StartAnimation("Opacity", seen);
            if (blur != null) blur.StartAnimation("Opacity", glass);
            gpu.Show(Bounds, false);
            FanGpu g = gpu;
            Later(DeskGlide.Lead, () => { if (!IsDisposed && gpu == g) DeskGlide.Swap(g, true, this); });
            Later(DeskGlide.Start + (int)(back ? CloseMs : OpenMs) + 16, () => { if (!IsDisposed && gpu == g) done(); });
            Program.Log("Widget gallery " + (back ? "close" : "open") + " started in " + cost.Elapsed.TotalMilliseconds.ToString("0.0") + " ms (compositor animation)");
            return true;
        }
    }
}
