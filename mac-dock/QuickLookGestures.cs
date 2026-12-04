// Quick Look pictures under the touchpad, as in Preview: pinch about the pointer, two-finger pan (Windows supplies the
// momentum), smart zoom, and rotation that follows the fingers and snaps to a quarter turn on release.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class QuickLookWindow
    {
        ZoomFeel feel;
        PointF pivot, glidePan;       // where the pinch is held; pan a smart zoom is heading for
        float glideFrom = 1, glideTo = 1;
        PointF glideStart;
        bool smartGlide;

        float spin;                   // live rotation in degrees, clockwise
        Spring spinSpring;
        float spinTarget;
        bool turning, spinSettling;
        VsyncDriver spinDriver;
        readonly FrameClock spinClock = new FrameClock();

        Timer menuWait;               // a two-finger tap is also a right click: the menu waits for a possible second tap
        int smartAt;

        bool Zoomable { get { return !marking && !isPdf && picture != null && !plain; } }
        bool InMotion { get { return (feel != null && feel.Moving) || turning || spinSettling; } }

        ZoomFeel Feel { get { return feel ?? (feel = new ZoomFeel(this, 1, 8, () => zoom, ApplyZoom)); } }

        RectangleF Content { get { return new RectangleF(0, Strip, ClientSize.Width, Math.Max(1, ClientSize.Height - Strip)); } }
        PointF Middle { get { return new PointF(Content.X + Content.Width / 2, Content.Y + Content.Height / 2); } }

        // The pan that keeps what is under "at" in place while the zoom changes.
        PointF PanAbout(PointF at, float before, float after, PointF was)
        {
            float k = after / before;
            PointF c = Middle;
            return new PointF(at.X - c.X - (at.X - c.X - was.X) * k, at.Y - c.Y - (at.Y - c.Y - was.Y) * k);
        }

        // The picture may not be dragged away from the window's edges.
        PointF Clamped(PointF p, float z)
        {
            RectangleF a = Content;
            float k = Math.Min(a.Width / picture.Width, a.Height / picture.Height) * z;
            float x = Math.Max(0, (picture.Width * k - a.Width) / 2), y = Math.Max(0, (picture.Height * k - a.Height) / 2);
            return new PointF(Math.Max(-x, Math.Min(x, p.X)), Math.Max(-y, Math.Min(y, p.Y)));
        }

        void ApplyZoom(float to)
        {
            if (picture == null) return;
            if (smartGlide)
            {
                float u = feel.Progress;
                pan = new PointF(glideStart.X + (glidePan.X - glideStart.X) * u, glideStart.Y + (glidePan.Y - glideStart.Y) * u);
                if (u >= 1) smartGlide = false;
            }
            else pan = Clamped(PanAbout(pivot, zoom, to, pan), Math.Max(1, to));
            zoom = to;
            Invalidate();
        }

        void PinchWheel(int delta, Point at)
        {
            if (turning) return; // rotating fingers also pinch a little
            smartGlide = false;
            pivot = at;
            Feel.Wheel(delta);
        }

        // Two-finger scrolling pans a zoomed picture.
        bool PanBy(float dx, float dy)
        {
            if (!Zoomable || zoom <= 1.001f) return false;
            pan = Clamped(new PointF(pan.X + dx, pan.Y + dy), zoom);
            Invalidate();
            return true;
        }

        // Smart zoom: between fit and actual size (twice the fit when the picture is already at full size).
        public void SmartZoom()
        {
            smartAt = Environment.TickCount;
            if (menuWait != null) menuWait.Stop();
            if (popup != null && !popup.IsDisposed) popup.Close();
            if (!Zoomable) return;
            float to = 1;
            if (zoom <= 1.01f)
            {
                float fit = Math.Min(Content.Width / picture.Width, Content.Height / picture.Height);
                to = fit < 0.95f ? Math.Min(8, 1 / fit) : 2;
            }
            glideStart = pan;
            glidePan = to == 1 ? PointF.Empty : Clamped(PanAbout(PointToClient(Cursor.Position), zoom, to, pan), to);
            smartGlide = true;
            Feel.GlideTo(to);
        }

        void RightClicked(Point at)
        {
            if (!Zoomable || !GestureActions.Enabled || !SetCfg.GetBool("gesture-zoom", true)) { ShowMore(PointToScreen(at)); return; }
            if (Environment.TickCount - smartAt < 300) return;
            if (menuWait == null)
            {
                menuWait = new Timer { Interval = 460 };
                menuWait.Tick += (s, e) => { menuWait.Stop(); ShowMore((Point)menuWait.Tag); };
                Disposed += (s, e) => menuWait.Dispose();
            }
            menuWait.Stop(); menuWait.Tag = PointToScreen(at); menuWait.Start();
        }

        // ---------- rotation ----------
        public void Spin(double degrees)
        {
            if (!CanRotate || marking) return;
            if (spinSettling) FinishSpin();
            turning = true;
            spin = (float)Math.Max(-135, Math.Min(135, degrees));
            Invalidate();
        }

        public void SpinEnd()
        {
            if (!turning) return;
            turning = false;
            spinTarget = Math.Abs(spin) >= 30 ? Math.Sign(spin) * 90 : 0;
            spinSpring = new Spring(spin);
            spinSettling = true;
            if (Motion.Reduced) { FinishSpin(); return; }
            if (spinDriver == null)
            {
                spinDriver = new VsyncDriver(this, SpinStep);
                Disposed += (s, e) => spinDriver.Dispose();
            }
            spinClock.Reset(); spinDriver.Wake();
        }

        void SpinStep()
        {
            if (IsDisposed) return;
            if (!spinSettling) { spinDriver.Sleep(); return; }
            spinSpring.Step(spinTarget, 18, 1, spinClock.Next());
            spin = (float)spinSpring.Value;
            if (spinSpring.IsSettled(spinTarget, 0.2)) FinishSpin();
            else Invalidate();
        }

        // At the quarter turn the live view and the turned picture look the same, so swapping them does not flash.
        void FinishSpin()
        {
            spinSettling = false;
            if (spinDriver != null) spinDriver.Sleep();
            float to = spinTarget;
            spin = 0;
            if (to != 0 && CanRotate) { pan = PointF.Empty; Turn(to > 0); }
            else Invalidate();
        }

        // A copy of the picture at its fitted size. GDI+ needs hundreds of ms to resample a large photo, but copies this
        // one in a few: the resting view is sharp, and moving frames sample it cheaply.
        Bitmap proxy;
        Bitmap proxyOf;
        int proxyTurns;

        Bitmap Proxy()
        {
            if (frames != null) return null; // an animation changes its pixels
            RectangleF a = Content;
            float k = Math.Min(a.Width / picture.Width, a.Height / picture.Height);
            if (k >= 1) return null;
            int w = Math.Max(1, (int)Math.Round(picture.Width * k)), h = Math.Max(1, (int)Math.Round(picture.Height * k));
            if (proxy != null && proxyOf == picture && proxyTurns == turns && proxy.Width == w && proxy.Height == h) return proxy;
            if (InMotion) return proxyOf == picture && proxyTurns == turns ? proxy : null;
            if (proxy != null) proxy.Dispose();
            else Disposed += (s, e) => { if (proxy != null) proxy.Dispose(); };
            proxy = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            proxyOf = picture; proxyTurns = turns;
            using (var g = Graphics.FromImage(proxy))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(picture, 0, 0, w, h);
            }
            return proxy;
        }

        void PaintPicture(Graphics g)
        {
            bool moving = InMotion || panning;
            Bitmap small = Proxy();
            Image source = small != null && zoom <= 1.25f ? small : picture;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.InterpolationMode = moving || source == small && zoom == 1 ? InterpolationMode.NearestNeighbor : InterpolationMode.Bilinear;
            int w = ClientSize.Width, h = ClientSize.Height;
            GraphicsState state = g.Save();
            g.SetClip(Content);
            if (spin != 0)
            {
                RectangleF a = Content;
                float now = Math.Min(a.Width / picture.Width, a.Height / picture.Height);
                float turned = Math.Min(a.Width / picture.Height, a.Height / picture.Width);
                float k = 1 + (turned / now - 1) * Math.Min(1, Math.Abs(spin) / 90);
                PointF c = Middle;
                g.TranslateTransform(c.X, c.Y); g.RotateTransform(spin); g.ScaleTransform(k, k); g.TranslateTransform(-c.X, -c.Y);
            }
            Fit(g, source, new RectangleF(w / 2f - w * zoom / 2 + pan.X, (h + Strip) / 2f - (h - Strip) * zoom / 2 + pan.Y, w * zoom, (h - Strip) * zoom), true);
            g.Restore(state);
        }
    }
}
