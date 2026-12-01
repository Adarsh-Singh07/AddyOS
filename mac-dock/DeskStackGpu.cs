// The stack swipe on the compositor: each card, the blur and the dots are visuals uploaded once; a frame only moves
// and fades them, nothing is redrawn. DeskStack.cs draws on the processor when this is not available. Also the
// hover pre-warm of the large view.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using Windows.UI.Composition;

namespace MacDock
{
    sealed partial class DeskWindow
    {
        FanGpu swipe;
        SpriteVisual[] cardNodes, dotNodes;
        SpriteVisual dotBack, glow;
        int warmed = -100000;

        // Before a click: the graphics window exists and the large view's fonts and pictures are loaded.
        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            if (!DeskExpand.Enabled || paging || pressed || unchecked(Environment.TickCount - warmed) < 10000) return;
            warmed = Environment.TickCount;
            BeginInvoke((Action)(() =>
            {
                try
                {
                    FanGpu.Warm();
                    using (var b = new Bitmap(520, 560, System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
                    using (Graphics g = Graphics.FromImage(b)) DeskArt.Detail(g, Item.Face(), new RectangleF(0, 0, 520, 560), new List<KeyValuePair<RectangleF, Action>>());
                }
                catch (Exception ex) { Program.Log("Widget pre-warm: " + ex.Message); }
            }));
        }

        static Bitmap Disc(int w, int h, Color c)
        {
            var b = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(b))
            using (GraphicsPath p = Layered.RoundedRect(new RectangleF(0, 0, w, h), Math.Min(w, h) / 2f))
            using (var brush = new SolidBrush(c)) { g.SmoothingMode = SmoothingMode.AntiAlias; g.FillPath(brush, p); }
            return b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        void SwipeStart()
        {
            try
            {
                if (!InPlainSight()) return; // partly under a window: draw in the tile itself
                swipe = FanGpu.Take();
                if (swipe == null) return;
                Compositor c = swipe.Compositor;
                ContainerVisual holder = c.CreateContainerVisual();
                holder.Size = new Vector2(Width, Height);
                CompositionRoundedRectangleGeometry shape = c.CreateRoundedRectangleGeometry();
                shape.Size = holder.Size; shape.CornerRadius = new Vector2(DeskArt.Radius * scale, DeskArt.Radius * scale);
                holder.Clip = c.CreateGeometricClip(shape);
                if (LiveBlur.On) { SpriteVisual blur = c.CreateSpriteVisual(); blur.Size = holder.Size; blur.Brush = swipe.Backdrop(); holder.Children.InsertAtTop(blur); }
                int n = Item.Cards.Count;
                glow = null;
                cardNodes = new SpriteVisual[n]; dotNodes = new SpriteVisual[n];
                for (int k = 0; k < n; k++)
                {
                    SpriteVisual v = c.CreateSpriteVisual(); v.IsVisible = false;
                    holder.Children.InsertAtTop(v); cardNodes[k] = v;
                }
                if (PressFx.On)
                    using (Bitmap light = PressFx.Glow(scale))
                    {
                        glow = c.CreateSpriteVisual(); glow.Brush = swipe.Upload(light); glow.Size = new Vector2(light.Width, light.Height);
                        holder.Children.InsertAtTop(glow);
                    }
                float top = Height / 2f - (n - 1) * 4.5f * scale;
                using (Bitmap back = Disc((int)(9 * scale), (int)(((n - 1) * 9 + 14) * scale), Color.FromArgb(110, 0, 0, 0)))
                {
                    dotBack = c.CreateSpriteVisual(); dotBack.Brush = swipe.Upload(back); dotBack.Size = new Vector2(back.Width, back.Height);
                    dotBack.Offset = new Vector3(Width - 11 * scale, top - 7 * scale, 0); dotBack.Opacity = 0; holder.Children.InsertAtTop(dotBack);
                }
                using (Bitmap dot = Disc(24, 24, Color.White))
                {
                    CompositionSurfaceBrush white = swipe.Upload(dot);
                    for (int k = 0; k < n; k++) { SpriteVisual v = c.CreateSpriteVisual(); v.Brush = white; v.Opacity = 0; holder.Children.InsertAtTop(v); dotNodes[k] = v; }
                }
                swipe.Root.Children.InsertAtTop(holder);
                SwipeMove(Item.Front);
                swipe.Show(Bounds); // on top: only used when nothing covers the tile
                var swap = new System.Windows.Forms.Timer { Interval = 16 };
                swap.Tick += (s, e) => { swap.Dispose(); if (paging && swipe != null) Veil(true); };
                swap.Start();
            }
            catch (Exception ex) { FanGpu.Fail(ex); SwipeEnd(); }
        }

        bool InPlainSight()
        {
            Rectangle b = Bounds;
            foreach (Point p in new[] { new Point(b.Width / 2, b.Height / 2), new Point(14, 14), new Point(b.Width - 14, 14), new Point(14, b.Height - 14), new Point(b.Width - 14, b.Height - 14) })
                if (WindowFromPoint(new Point(b.Left + p.X, b.Top + p.Y)) != Handle) return false;
            return true;
        }

        void SwipeMove(double pos)
        {
            if (glow != null)
            {
                System.Drawing.Point at = System.Windows.Forms.Cursor.Position;
                glow.IsVisible = Bounds.Contains(at);
                glow.Offset = new Vector3(at.X - Left - glow.Size.X / 2, at.Y - Top - glow.Size.Y / 2, 0);
            }
            for (int k = 0; k < cardNodes.Length; k++)
            {
                float d = (float)(k - pos), away = Math.Min(1, Math.Abs(d)), z = 1 - 0.14f * away;
                SpriteVisual v = cardNodes[k];
                v.IsVisible = away < 0.999f;
                if (v.IsVisible && v.Brush == null) v.Brush = swipe.Upload(Page(k));
                v.Size = new Vector2(Width * z, Height * z);
                v.Offset = new Vector3(Width * (1 - z) / 2, Height / 2f + d * Height * 0.96f - Height * z / 2, 0);
                v.Opacity = 1 - 0.55f * away;
            }
            float shown = (float)Math.Max(0, Math.Min(1, dots)), top = Height / 2f - (dotNodes.Length - 1) * 4.5f * scale;
            dotBack.Opacity = shown;
            for (int k = 0; k < dotNodes.Length; k++)
            {
                float on = (float)Math.Max(0, 1 - Math.Abs(k - pos)), r = (2.2f + 0.6f * on) * scale;
                dotNodes[k].Size = new Vector2(r * 2, r * 2);
                dotNodes[k].Offset = new Vector3(Width - 6.5f * scale - r, top + k * 9 * scale - r, 0);
                dotNodes[k].Opacity = shown * (95 + 145 * on) / 255f;
            }
        }

        // The real tile is already back underneath: the graphics window goes one refresh later.
        void SwipeEnd()
        {
            FanGpu g = swipe;
            if (g == null) return;
            swipe = null; cardNodes = dotNodes = null;
            var t = new System.Windows.Forms.Timer { Interval = 16 };
            t.Tick += (s, e) => { t.Dispose(); g.Release(); };
            t.Start();
        }
    }
}
