// macOS-style overlay scrollbar: a layered child window laid over the right edge of a scrolling control, so it never
// takes layout space or repaints the content. Hidden at rest, fades in on scroll or hover, widens on hover, draggable.
// Frames come from VsyncDriver (monitor refresh rate), timed with IslandTime.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MacDock
{
    sealed class OverlayScrollbar : Control
    {
        const float Rest = 6f, Wide = 10f, Inset = 2f, End = 4f, MinThumb = 36f;
        const double Hold = 0.9; // seconds the thumb stays after the last scroll

        readonly Func<int> content, view;
        readonly Func<int> offset;
        readonly Action<float, bool> move; // (new offset, true = glide there)
        VsyncDriver drv;
        Surface surface;
        double lastScroll = -10, lastTick, alpha, grow;
        bool over;
        float dragY, dragOff, lastOff, velocity;
        double moved;
        long shownState = -1;

        public bool Dragging { get; private set; }

        public OverlayScrollbar(Func<int> content, Func<int> view, Func<int> offset, Action<float, bool> move)
        {
            this.content = content; this.view = view; this.offset = offset; this.move = move;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint, true);
            SetStyle(ControlStyles.Selectable, false);
        }

        protected override CreateParams CreateParams
        {
            get { var p = base.CreateParams; p.ExStyle |= 0x00080000; return p; } // WS_EX_LAYERED
        }

        protected override void OnPaint(PaintEventArgs e) { }
        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0317 || m.Msg == 0x0318) return; // WM_PRINT(CLIENT): stay out of page snapshots
            base.WndProc(ref m);
        }

        // The content scrolled.
        public void Poke() { lastScroll = IslandTime.Now; Wake(); }

        // The content was replaced: hide at once.
        public void Reset()
        {
            lastScroll = -10; alpha = grow = 0; Dragging = false;
            if (drv != null) drv.Sleep();
            Draw(true);
        }

        void Wake()
        {
            if (!IsHandleCreated || IsDisposed) return;
            if (drv == null) drv = new VsyncDriver(this, Tick);
            if (!drv.Active) { lastTick = IslandTime.Now; drv.Wake(); }
        }

        void Tick()
        {
            double t = IslandTime.Now, dt = drv.Frame(Math.Max(0.001, Math.Min(0.05, t - lastTick)));
            lastTick = t;
            bool hot = over || Dragging, show = hot || t - lastScroll < Hold;
            alpha += ((show ? 1 : 0) - alpha) * (1 - Math.Exp(-dt * (show ? 24 : 8)));
            grow += ((hot ? 1 : 0) - grow) * (1 - Math.Exp(-dt * 18));
            if (!show && alpha < 0.01) { alpha = 0; grow = 0; drv.Sleep(); }
            Draw(false);
        }

        bool Metrics(out float top, out float len, out int range)
        {
            int total = content(), page = view();
            range = total - page;
            float track = Height - 2 * End;
            top = len = 0;
            if (range <= 0 || track < MinThumb) return false;
            len = Math.Max(MinThumb, track * page / total);
            top = End + (track - len) * Math.Max(0, Math.Min(range, offset())) / range;
            return true;
        }

        void Draw(bool force)
        {
            if (!IsHandleCreated || IsDisposed || Width < 1 || Height < 1) return;
            float top, len; int range;
            bool can = Metrics(out top, out len, out range);
            long state = !can ? 0 : 1 + (long)(alpha * 255) + ((long)(grow * 64) << 9) + ((long)(top * 4) << 17) + ((long)(len * 4) << 40) + (SetUi.Dark ? 1L << 62 : 0);
            if (!force && state == shownState) return;
            shownState = state;
            if (surface == null || surface.Width != Width || surface.Height != Height)
            {
                if (surface != null) surface.Dispose();
                surface = new Surface(Width, Height);
            }
            using (Graphics g = surface.Begin())
            {
                if (can)
                {
                    g.Clear(Color.FromArgb(1, 0, 0, 0)); // invisible, but catches the pointer; nothing to scroll = click-through
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    int ink = SetUi.Dark ? 255 : 0;
                    float w = Rest + (Wide - Rest) * (float)grow, x = Width - Inset - w;
                    if (alpha > 0 && grow > 0.01)
                        Pill(g, Color.FromArgb((int)(18 * alpha * grow), ink, ink, ink), new RectangleF(Width - Inset - Wide - 1, 1, Wide + 2, Height - 2));
                    if (alpha > 0)
                        Pill(g, Color.FromArgb((int)(((SetUi.Dark ? 100 : 90) + 45 * grow) * alpha), ink, ink, ink), new RectangleF(x, top, w, len));
                }
            }
            surface.Present(Handle, Left, Top);
        }

        static void Pill(Graphics g, Color c, RectangleF r)
        {
            using (var path = SetUi.Round(r, r.Width / 2f - 0.01f))
            using (var b = new SolidBrush(c)) g.FillPath(b, path);
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); shownState = -1; }
        protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (Visible) Draw(true); }
        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Draw(true); }
        protected override void OnLocationChanged(EventArgs e) { base.OnLocationChanged(e); Draw(true); }

        // The content's size changed under the bar.
        public void Sync() { Draw(false); }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); over = true; Wake(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); over = false; lastScroll = IslandTime.Now - Hold * 0.6; Wake(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            float top, len; int range;
            if (e.Button != MouseButtons.Left || !Metrics(out top, out len, out range)) return;
            if (e.Y < top || e.Y > top + len) { move(offset() + (e.Y < top ? -1 : 1) * view() * 0.9f, true); Poke(); return; } // track: one page
            move(offset(), false); // stops a glide
            Dragging = true; dragY = e.Y; dragOff = lastOff = offset(); velocity = 0; moved = IslandTime.Now;
            Wake();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            float top, len; int range;
            if (!Dragging || !Metrics(out top, out len, out range)) return;
            float travel = Height - 2 * End - len;
            if (travel <= 0) return;
            float to = Math.Max(0, Math.Min(range, dragOff + (e.Y - dragY) * range / travel));
            double t = IslandTime.Now;
            if (t - moved > 0.004) { velocity = velocity * 0.4f + (float)((to - lastOff) / (t - moved)) * 0.6f; moved = t; lastOff = to; }
            move(to, false);
            Poke();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!Dragging) return;
            Dragging = false;
            // Inertia: a release while still moving coasts on.
            if (IslandTime.Now - moved < 0.06 && Math.Abs(velocity) > 250) move(offset() + velocity * 0.1f, true);
            else move(offset(), false);
            Poke();
        }

        protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if (Dragging && !Capture) { Dragging = false; Poke(); } }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (drv != null) { drv.Dispose(); drv = null; }
                if (surface != null) { surface.Dispose(); surface = null; }
            }
            base.Dispose(disposing);
        }
    }
}
