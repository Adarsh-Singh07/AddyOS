// The expand / collapse motion on the compositor: the blur, a rounded clip, the tile's picture and the large view are
// visuals animated by Windows at the screen's refresh rate; nothing is redrawn or moved by MacDock while it runs.
// The blur is in the first frame. DeskExpand.Frame is the processor fallback.

using System;
using System.Diagnostics;
using System.Drawing;
using System.Numerics;
using System.Runtime.CompilerServices;
using Windows.UI.Composition;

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
            Rectangle tile = from.Bounds, big = Bounds, all = Rectangle.Union(tile, big);
            Rectangle start = back ? big : tile, end = back ? tile : big;
            float small = DeskArt.Radius * from.Zoom, large = DeskArt.PanelRadius * scale;
            double length = back ? CloseMs : OpenMs;
            Compositor c = gpu.Compositor;

            ContainerVisual holder = c.CreateContainerVisual();
            holder.Size = new Vector2(all.Width, all.Height);
            CompositionRoundedRectangleGeometry shape = c.CreateRoundedRectangleGeometry();
            holder.Clip = c.CreateGeometricClip(shape);
            if (LiveBlur.On)
            {
                SpriteVisual blur = c.CreateSpriteVisual();
                blur.Size = holder.Size;
                blur.Brush = gpu.Backdrop();
                holder.Children.InsertAtTop(blur);
            }
            SpriteVisual a = c.CreateSpriteVisual(), b = c.CreateSpriteVisual();
            a.Brush = gpu.Upload(from.Picture); b.Brush = gpu.Upload(surface.Bitmap);
            holder.Children.InsertAtTop(a); holder.Children.InsertAtTop(b);

            var linear = c.CreateLinearEasingFunction();
            var at3 = c.CreateVector3KeyFrameAnimation();
            var at2 = c.CreateVector2KeyFrameAnimation();
            var size = c.CreateVector2KeyFrameAnimation();
            var corner = c.CreateVector2KeyFrameAnimation();
            var old = c.CreateScalarKeyFrameAnimation();
            var fresh = c.CreateScalarKeyFrameAnimation();
            const int Samples = 60;
            for (int k = 0; k <= Samples; k++)
            {
                float t = k / (float)Samples;
                float p = (float)Curve(t), q = back ? 1 - p : p; // q: how far towards the large view
                var o = new Vector2(start.X + (end.X - start.X) * p - all.X, start.Y + (end.Y - start.Y) * p - all.Y);
                var z = new Vector2(start.Width + (end.Width - start.Width) * p, start.Height + (end.Height - start.Height) * p);
                float rad = small + (large - small) * q, mix = CrossOver(q);
                var r = new Vector2(rad, rad);
                if (k == 0)
                {
                    a.Offset = b.Offset = new Vector3(o, 0); a.Size = b.Size = z; shape.Offset = o; shape.Size = z; shape.CornerRadius = r;
                    a.Opacity = 1 - mix; b.Opacity = mix;
                }
                at3.InsertKeyFrame(t, new Vector3(o, 0), linear); at2.InsertKeyFrame(t, o, linear);
                size.InsertKeyFrame(t, z, linear); corner.InsertKeyFrame(t, r, linear);
                old.InsertKeyFrame(t, 1 - mix, linear); fresh.InsertKeyFrame(t, mix, linear);
            }
            TimeSpan span = TimeSpan.FromMilliseconds(length);
            at3.Duration = at2.Duration = size.Duration = corner.Duration = old.Duration = fresh.Duration = span;
            gpu.Root.Children.InsertAtTop(holder);
            foreach (SpriteVisual v in new[] { a, b }) { v.StartAnimation("Offset", at3); v.StartAnimation("Size", size); }
            a.StartAnimation("Opacity", old); b.StartAnimation("Opacity", fresh);
            shape.StartAnimation("Offset", at2); shape.StartAnimation("Size", size); shape.StartAnimation("CornerRadius", corner);
            gpu.Show(all);
            // swap with the real windows only once the compositor has the first picture up
            // one refresh after the compositor has the first picture, the real window underneath gives way
            Later(16, () => { if (back) Hide(); else from.Veil(true); });
            if (back) Later((int)length, () => { if (!from.IsDisposed) from.Veil(false); });
            Later((int)length + 16, () => { if (back) Close(); else Settle(); });
            Program.Log("Widget " + item.Type + (back ? " collapse" : " expand") + " on the compositor, started in " + cost.Elapsed.TotalMilliseconds.ToString("0.0") + " ms");
            return true;
        }

        // The change from the tile's layout to the large one: short and eased, so the two are barely seen together.
        static float CrossOver(float q) { float u = Math.Max(0, Math.Min(1, (q - 0.18f) / 0.22f)); return u * u * (3 - 2 * u); }

        void Later(int ms, Action work)
        {
            var t = new System.Windows.Forms.Timer { Interval = ms };
            t.Tick += (o, e) => { t.Dispose(); if (!IsDisposed) work(); };
            t.Start();
        }
    }
}
