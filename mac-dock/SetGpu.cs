// Settings motion (page scroll and page cross-fade) through GpuSurface: the page snapshot is taken once and frames only
// move or blend it.

using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MacDock
{
    // Shows a page snapshot (scrolled by Off) and, during a cross-fade, a second image on top. Borrows the bitmaps.
    sealed class SetGpuView : Control
    {
        public Bitmap Under, Over;
        public int Off;
        public float Alpha;
        readonly GpuSurface gpu = new GpuSurface();
        bool buffered;

        public SetGpuView()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.Opaque, true);
            SetBuffered(!GpuSurface.Usable);
        }

        // WinForms' back buffer would be blitted over the GPU frame, so it is only on for the CPU path.
        void SetBuffered(bool on) { buffered = on; SetStyle(ControlStyles.OptimizedDoubleBuffer, on); DoubleBuffered = on; }

        public void Clear() { Under = Over = null; gpu.DropTextures(); }

        // A hidden view gives its graphics device back after a moment (kept briefly so back-to-back scrolls reuse it).
        System.Windows.Forms.Timer release;
        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (release == null) { release = new System.Windows.Forms.Timer { Interval = 1500 }; release.Tick += (s, a) => { release.Stop(); if (!Visible) gpu.Dispose(); }; }
            release.Stop(); if (!Visible) release.Start();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            if (GpuSurface.Usable)
            {
                if (buffered) { SetBuffered(false); Invalidate(); return; }
                if (gpu.Draw(Handle, Width, Height, SetUi.Content, Under, Off, Over, Alpha)) { SettingsForm.SnapPaintCost(sw.Elapsed.TotalMilliseconds); return; }
            }
            if (!buffered) { SetBuffered(true); Invalidate(); return; }
            var g = e.Graphics;
            g.Clear(SetUi.Content);
            if (Under != null) g.DrawImageUnscaled(Under, 0, -Off);
            if (Over != null)
                using (var ia = new ImageAttributes())
                {
                    ia.SetColorMatrix(new ColorMatrix { Matrix33 = Alpha });
                    g.DrawImage(Over, new Rectangle(0, 0, Over.Width, Over.Height), 0, 0, Over.Width, Over.Height, GraphicsUnit.Pixel, ia);
                }
            SettingsForm.SnapPaintCost(sw.Elapsed.TotalMilliseconds);
        }

        protected override void Dispose(bool disposing) { if (disposing) { if (release != null) release.Dispose(); gpu.Dispose(); } base.Dispose(disposing); }
    }

    sealed partial class SettingsForm
    {
        // ----- cached page snapshot (GPU path) -----
        // The picture of the whole page is taken while the window is idle and kept until something on the page repaints,
        // so the first scroll notch and the next page fade don't have to redraw every control first.

        Bitmap pageBmp; Panel pageOf; bool pageStale = true;
        System.Windows.Forms.Timer presnapTimer;
        int changedAt;
        readonly System.Collections.Generic.HashSet<Control> watched = new System.Collections.Generic.HashSet<Control>();

        void Watch(Control c)
        {
            if (!watched.Add(c)) return;
            c.Invalidated += (s, e) => PageChanged();
            c.SizeChanged += (s, e) => PageChanged();
            c.ControlAdded += (s, e) => { Watch(e.Control); PageChanged(); };
            c.ControlRemoved += (s, e) => PageChanged();
            c.Disposed += (s, e) => watched.Remove(c);
            foreach (Control k in c.Controls) Watch(k);
        }

        void PageChanged()
        {
            pageStale = true;
            if (!GpuSurface.Usable || IsDisposed) return;
            if (presnapTimer == null)
            {
                presnapTimer = new System.Windows.Forms.Timer { Interval = 250 };
                presnapTimer.Tick += (s, e) =>
                {
                    if (unchecked(Environment.TickCount - changedAt) < 200) return; // still changing
                    presnapTimer.Stop();
                    if (!IsDisposed && Visible && snap == null && fadeCover == null && (vsync == null || !vsync.Active)) PageSnapshot();
                };
                Disposed += (s, e) => { presnapTimer.Dispose(); DropPageBitmap(); };
            }
            changedAt = Environment.TickCount;
            if (!presnapTimer.Enabled) presnapTimer.Start();
        }

        bool PageSnapshotCurrent { get { return pageBmp != null && !pageStale && pageOf == body && pageBmp.Width == body.Width && pageBmp.Height == body.Height; } }

        void DropPageBitmap()
        {
            if (snapView != null) snapView.Clear();
            if (pageBmp != null) { pageBmp.Dispose(); pageBmp = null; }
            pageOf = null; pageStale = true;
        }

        // The whole page as a bitmap, or null when it fits the window (nothing to scroll) or is too tall for a texture.
        Bitmap PageSnapshot()
        {
            if (GpuSurface.Usable && PageSnapshotCurrent) return pageBmp;
            DropPageBitmap();
            int w = body.Width, h = body.Height;
            if (NoSnap || w < 1 || h <= viewport.Height || h > 14000) return null;
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            try { body.DrawToBitmap(bmp, new Rectangle(0, 0, w, h)); }
            catch { bmp.Dispose(); return null; }
            pageBmp = bmp; pageOf = body; pageStale = false;
            return bmp;
        }

        // A freshly built page as it will appear: only the controls inside the window are drawn. Drawing the whole
        // viewport also painted every control further down the page (160 on Dynamic Island).
        Bitmap VisibleImage()
        {
            var img = new Bitmap(viewport.Width, viewport.Height, PixelFormat.Format32bppPArgb);
            try
            {
                using (var g = Graphics.FromImage(img)) g.Clear(SetUi.Content);
                var view = new Rectangle(0, 0, img.Width, img.Height);
                for (int i = body.Controls.Count - 1; i >= 0; i--)
                {
                    Control c = body.Controls[i];
                    var r = new Rectangle(c.Left + body.Left, c.Top + body.Top, c.Width, c.Height);
                    if (r.Width > 0 && r.Height > 0 && r.IntersectsWith(view)) c.DrawToBitmap(img, r);
                }
                return img;
            }
            catch (Exception ex) { Program.Log(ex); img.Dispose(); return null; }
        }

        // The replaced page is destroyed after the cross-fade, so tearing down its controls doesn't delay the new one.
        void Retire(Panel old)
        {
            old.Visible = false;
            var t = new System.Windows.Forms.Timer { Interval = 200 };
            t.Tick += (s, e) => { t.Dispose(); if (!old.IsDisposed) { viewport.Controls.Remove(old); old.Dispose(); } };
            t.Start();
        }

        // What the viewport shows right now, cut from the cached page picture when it is current.
        Bitmap ViewportImage()
        {
            var img = new Bitmap(viewport.Width, viewport.Height, PixelFormat.Format32bppPArgb);
            try
            {
                if (GpuSurface.Usable && PageSnapshotCurrent)
                    using (var g = Graphics.FromImage(img)) { g.Clear(SetUi.Content); g.DrawImageUnscaled(pageBmp, 0, -scroll); }
                else viewport.DrawToBitmap(img, new Rectangle(0, 0, img.Width, img.Height));
                return img;
            }
            catch { img.Dispose(); return null; }
        }
    }
}
