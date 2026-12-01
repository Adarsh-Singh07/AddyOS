// The "Check for Updates..." banner: a macOS notification at the top right, on live glass with the soft rim of the
// menus. One banner at a time: each new state rewrites it. A click dismisses it.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MacDock
{
    sealed class UpdateToast : Form
    {
        const float W = 348, Radius = 22, Pad = 14, IconSize = 40, TextX = Pad + IconSize + 11;
        const double InMs = 340, OutMs = 200;

        static UpdateToast current; // UI thread only

        // "seconds": how long it stays once shown. Safe from any thread.
        internal static void Post(string body, int seconds = 6) { OnUi(() => Open(body, seconds)); }
        internal static void Dismiss() { OnUi(() => { if (current != null) current.Leave(); }); }

        static void OnUi(Action a)
        {
            DockForm dock = DockForm.Instance;
            Action safe = () => { try { a(); } catch (Exception ex) { Program.Log("update banner: " + ex); } };
            if (dock != null && dock.IsHandleCreated && dock.InvokeRequired) dock.BeginInvoke(safe);
            else safe();
        }

        static void Open(string body, int seconds)
        {
            if (current != null && !current.IsDisposed && !current.leaving) { current.Say(body, seconds); return; }
            current = new UpdateToast();
            current.Say(body, seconds);
            current.Show();
        }

        readonly float scale, system;
        readonly Bitmap logo = DockForm.Logo();
        readonly Timer life = new Timer();
        readonly FrameClock clock = new FrameClock();
        VsyncDriver vsync;
        Surface surface;
        string text = "";
        Rectangle box;
        double animT, shown, from;
        bool leaving, started;

        UpdateToast()
        {
            Screen screen = Screen.PrimaryScreen;
            scale = Dpi.Of(screen);
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) system = g.DpiX / 96f;
            FormBorderStyle = FormBorderStyle.None; AutoScaleMode = AutoScaleMode.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
            Rectangle wa = screen.WorkingArea;
            int w = (int)Math.Round(W * scale), margin = (int)Math.Round(12 * scale);
            int top = wa.Top > screen.Bounds.Top ? wa.Top + margin / 2 + 2 : wa.Top + (int)Math.Round(40 * scale); // under the menu bar
            box = new Rectangle(wa.Right - w - margin, top, w, 1);
            life.Tick += (s, e) => Leave();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x80000 | 0x80 | 0x8 | 0x08000000; // layered, tool window, topmost, no-activate
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        void Say(string body, int seconds)
        {
            text = Typography.Safe(body);
            life.Stop(); life.Interval = Math.Max(1, seconds) * 1000; life.Start();
            if (IsHandleCreated) Redraw();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            vsync = new VsyncDriver(this, Animate);
            Redraw();
            vsync.Wake();
        }

        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); Leave(); }

        void Leave()
        {
            if (leaving || IsDisposed) return;
            leaving = true; life.Stop();
            from = shown; animT = 0; started = false;
            clock.Reset();
            vsync.Wake();
        }

        void Animate()
        {
            if (IsDisposed || !IsHandleCreated) return;
            double dt = clock.Next();
            if (started) animT += vsync.Frame(dt) * 1000; else { started = true; animT = vsync.Dt * 1000; }
            double length = Motion.Reduced ? 0 : leaving ? OutMs : InMs;
            double t = length <= 0 ? 1 : Math.Min(1, animT / length);
            shown = leaving ? from * (1 - t) : 1 - Math.Pow(1 - t, 3);
            if (leaving && t >= 1) { vsync.Sleep(); Close(); return; }
            Push();
            if (t >= 1) vsync.Sleep();
        }

        // Slides in from the right while fading, and leaves the same way. The blur follows the window.
        void Push()
        {
            if (surface == null) return;
            int slide = (int)Math.Round((1 - shown) * 48 * scale);
            surface.Present(Handle, box.X + slide, box.Y, (byte)Math.Round(255 * Math.Max(0, Math.Min(1, shown))));
        }

        void Redraw()
        {
            Font title = Typography.Text(10f / system, Weight.Semibold), when = Typography.Text(8.5f / system);
            Font body = Typography.FontFor(Typography.Text(10f / system), text);
            float textW = W - TextX - Pad, titleH, bodyH;
            using (var probe = new Bitmap(1, 1))
            using (Graphics g = Graphics.FromImage(probe))
            using (var sf = Wrap())
            {
                Typography.Prepare(g);
                titleH = title.GetHeight(g);
                bodyH = Math.Min((float)Math.Ceiling(body.GetHeight(g) * 3) + 1, g.MeasureString(text, body, new SizeF(textW, 400), sf).Height);
            }
            float h = Math.Max(IconSize + Pad * 2, Pad + titleH + 1 + bodyH + Pad);
            int ph = (int)Math.Round(h * scale);
            if (surface == null || surface.Height != ph)
            {
                if (surface != null) surface.Dispose();
                surface = new Surface(box.Width, ph);
                box.Height = ph;
            }

            bool light = Theme.Light;
            Color ink = light ? Color.FromArgb(28, 28, 30) : Color.FromArgb(244, 244, 247);
            Color soft = light ? Color.FromArgb(150, 40, 40, 46) : Color.FromArgb(150, 235, 235, 245);
            var edge = new RectangleF(0.5f, 0.5f, box.Width / scale - 1.5f, box.Height / scale - 1.5f);
            using (Graphics g = surface.Begin())
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                Typography.Prepare(g);
                g.ScaleTransform(scale, scale);
                using (GraphicsPath p = Layered.RoundedRect(edge, Radius))
                {
                    using (var tint = new SolidBrush(GlassPanel.TileTint(LiveBlur.On, 40))) g.FillPath(tint, p);
                    // The menus' soft rim: the glass rim once at low strength, plus a faint dark hairline in light mode.
                    if (light || !GlassRim.On)
                        using (var pen = new Pen(light ? Color.FromArgb(20, 0, 0, 0) : Color.FromArgb(44, 255, 255, 255))) g.DrawPath(pen, p);
                    if (GlassRim.On) GlassRim.Draw(g, edge, Radius, 1f, false, null, GlassRim.Soft);
                }
                float ch = box.Height / scale;
                g.DrawImage(logo, new RectangleF(Pad, (ch - IconSize) / 2, IconSize, IconSize));
                float top = (ch - titleH - 1 - bodyH) / 2;
                using (var fg = new SolidBrush(ink))
                using (var dim = new SolidBrush(soft))
                using (var right = new StringFormat { Alignment = StringAlignment.Far })
                using (var sf = Wrap())
                {
                    g.DrawString("Software Update", title, fg, TextX, top);
                    g.DrawString("now", when, dim, new RectangleF(TextX, top + 1, textW, titleH + 2), right);
                    g.DrawString(text, body, fg, new RectangleF(TextX, top + titleH + 1, textW, bodyH + 1), sf);
                }
            }
            LiveBlur.Set(this, new GlassShape(new RectangleF(0.5f, 0.5f, box.Width - 1.5f, box.Height - 1.5f), Radius * scale));
            Push();
        }

        static StringFormat Wrap() { return new StringFormat { Trimming = StringTrimming.EllipsisWord, FormatFlags = StringFormatFlags.LineLimit }; }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (current == this) current = null;
            if (vsync != null) vsync.Dispose();
            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { life.Dispose(); logo.Dispose(); if (surface != null) surface.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
