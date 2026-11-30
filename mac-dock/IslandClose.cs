// Two things that showed as flashes: the open panel's content vanishing in the first frame of a close, and a
// window shown again after being hidden still holding the frame it was hidden with.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace MacDock
{
    sealed partial class IslandForm
    {
        Mode drawnMode = Mode.Idle;   // the mode the last full paint showed
        Surface ghost;                // the panel as it looked when it started to close
        RectangleF ghostRect;         // where it was, in canvas units

        // Call before the surface is cleared: it still holds the last frame.
        void KeepGhost(float us)
        {
            if (mode != Mode.Idle) DropGhost();
            else if (drawnMode == Mode.Panel && !noPresent && curH > IdleH + 40)
            {
                DropGhost();
                var px = new Rectangle((int)Math.Floor((CanvasW - curW) / 2 * us), 0, (int)Math.Ceiling(curW * us), (int)Math.Ceiling((curH + IdleYOff()) * us));
                px.Intersect(new Rectangle(0, 0, surface.Width, surface.Height));
                if (px.Width > 0 && px.Height > 0)
                {
                    ghost = IslandCfg.NewSurface(px.Width, px.Height);
                    ghost.Copy(surface, new Point(-px.X, -px.Y), new Rectangle(0, 0, px.Width, px.Height));
                    ghostRect = new RectangleF(px.X / us, px.Y / us, px.Width / us, px.Height / us);
                }
            }
            drawnMode = mode;
        }

        // The closing panel fades out inside the shrinking pill. Blended by GDI (call after GDI+ has let go of the
        // surface): a GDI+ image with a colour matrix took 5-15 ms a frame on a large panel.
        void DrawGhost(RectangleF pill, float radius, float us)
        {
            if (ghost == null) return;
            float left = (float)((curH - IdleH) / Math.Max(1, ghostRect.Height - IdleH));
            if (left < 0.2f) { DropGhost(); return; }
            float a = Math.Min(1, (left - 0.2f) / 0.75f);
            using (GraphicsPath inside = Continuous(RectangleF.Inflate(pill, -1.5f, -1.5f), Math.Max(1, radius - 1.5f)))
            using (var scale = new Matrix(us, 0, 0, us, 0, 0))
            {
                inside.Transform(scale);
                surface.BlendWithin(ghost, new Point((int)Math.Round(ghostRect.X * us), (int)Math.Round(ghostRect.Y * us)), inside, (byte)(255 * a * a));
            }
        }

        void DropGhost()
        {
            if (ghost == null) return;
            ghost.Dispose();
            ghost = null;
        }

        // A hidden layered window keeps its last frame: paint the current state before it can be seen again.
        void ShowFresh()
        {
            if (mode == Mode.Panel) mode = Mode.Idle;
            if (mode == Mode.Idle)
            {
                springW.Snap(CompactW); springH.Snap(IdleH); targetW = CompactW; targetH = IdleH;
            }
            drawnMode = mode;
            DropGhost();
            DropContentCache();
            prevDirty = Rectangle.Empty;
            Redraw();
            Show();
            Raise();
        }
    }
}
