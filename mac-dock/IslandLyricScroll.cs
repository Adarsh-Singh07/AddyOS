// Scrolling the expanded card's lyrics by wheel, touchpad or drag. A hand on the list pauses the auto-follow; it
// resumes a few seconds after the list comes to rest. A drag released with speed keeps gliding. Also the pointer
// hooks a sheet view can use for this.

using System;
using System.Drawing;
using System.Windows.Forms;

namespace MacDock
{
    abstract partial class SheetView
    {
        public virtual bool Wheel(int delta, Point at) { return false; }  // true: the view took the wheel
        public virtual bool Press(Point at) { return false; }            // true: moves and the release follow
        public virtual void Dragged(Point at) { }
        public virtual bool Released() { return false; }                 // true: it was a drag, not a tap
    }

    sealed partial class IslandSheet
    {
        bool pressed;
        // Level sliders as last drawn; a held one follows the pointer until the button is let go.
        readonly System.Collections.Generic.List<Tuple<RectangleF, Action<float>>> sliders = new System.Collections.Generic.List<Tuple<RectangleF, Action<float>>>();
        Tuple<RectangleF, Action<float>> sliding;

        void Slide(Point at)
        {
            sliding.Item2(Math.Max(0, Math.Min(1, (at.X - sliding.Item1.Left) / sliding.Item1.Width)));
            Changed();
        }

        Point Drawn(Point p) { return new Point((int)(p.X / us), (int)(p.Y / us)); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (closing || e.Button != MouseButtons.Left) return;
            Point at = Drawn(e.Location);
            sliding = sliders.FindLast(x => RectangleF.Inflate(x.Item1, 6, 10 * Ds).Contains(at));
            if (sliding != null) Slide(at);
            else { Fx.Down(at); pressed = view.Press(at); }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!closing && sliding == null) Fx.Move(Drawn(e.Location));
            if (sliding != null && !closing)
            {
                if ((e.Button & MouseButtons.Left) == 0) sliding = null; else Slide(Drawn(e.Location));
                return;
            }
            if (!pressed || closing) return;
            if ((e.Button & MouseButtons.Left) == 0) { EndPress(); return; }
            view.Dragged(Drawn(e.Location));
            if (view.Animating && (frames == null || !frames.Active)) Changed();
        }

        bool EndPress()
        {
            if (!pressed) return false;
            pressed = false;
            bool dragged = view.Released();
            if (dragged) Changed();
            return dragged;
        }
    }

    sealed partial class IslandForm
    {
        internal sealed partial class NowPlayingView
        {
            const double Resume = 3; // seconds at rest before the list follows the song again
            RectangleF lyricArea;    // where the list can be grabbed; empty while it isn't showing
            double scrollMin, scrollMax, handTarget, handAt = -100, fling, dragFrom, dragSpeed, dragT;
            float pressY, dragY;
            bool held, dragging, placed;

            double Clock { get { return lyricClock.Elapsed.TotalSeconds; } }
            double Within(double v) { return Math.Max(scrollMin, Math.Min(scrollMax, v)); }

            // The first touch takes the list from wherever it is.
            void Take()
            {
                if (Clock - handAt >= Resume) handTarget = lyricScroll.Value;
                handAt = Clock;
            }

            public override bool Wheel(int delta, Point at)
            {
                if (lyricArea.IsEmpty || !lyricArea.Contains(at)) return false;
                Take();
                fling = 0;
                handTarget = Within(handTarget - delta / 120.0 * 64 * S.Ds); // a touchpad's small steps add up the same way
                moving = true;
                return true;
            }

            public override bool Press(Point at)
            {
                if (lyricArea.IsEmpty || !lyricArea.Contains(at)) return false;
                held = true; dragging = false; pressY = dragY = at.Y;
                if (Math.Abs(fling) > 0) { fling = 0; handTarget = lyricScroll.Value; dragging = true; } // catching a glide is not a tap
                return true;
            }

            public override void Dragged(Point at)
            {
                if (!held) return;
                if (!dragging && Math.Abs(at.Y - pressY) < 5 * S.Ds) return;
                if (!dragging || dragT == 0) { Take(); dragFrom = lyricScroll.Value; pressY = at.Y; dragSpeed = 0; dragT = Clock; dragY = at.Y; }
                dragging = true; moving = true;
                double now = Clock, dt = now - dragT;
                if (dt >= 0.008) { dragSpeed = dragSpeed * 0.4 + 0.6 * (dragY - at.Y) / dt; dragT = now; dragY = at.Y; }
                handTarget = Within(dragFrom - (at.Y - pressY));
                lyricScroll.Snap(handTarget);
                handAt = now;
            }

            public override bool Released()
            {
                bool was = dragging;
                if (was)
                {
                    fling = Clock - dragT < 0.08 ? Math.Max(-3000, Math.Min(3000, dragSpeed)) : 0;
                    handAt = Clock;
                    moving = true;
                }
                held = dragging = false; dragT = 0;
                return was;
            }

            // Moves the list one frame; "follow" is where the song wants it (plain lyrics have no such place).
            double StepScroll(double dt, double? follow)
            {
                double now = Clock;
                if (dragging) return lyricScroll.Value;
                if (Math.Abs(fling) > 0)
                {
                    handTarget = Within(handTarget + fling * dt);
                    fling *= Math.Exp(-4 * dt);
                    if (Math.Abs(fling) < 12 || handTarget <= scrollMin || handTarget >= scrollMax) fling = 0;
                    lyricScroll.Snap(handTarget);
                    handAt = now;
                    return lyricScroll.Value;
                }
                bool byHand = !follow.HasValue || now - handAt < Resume;
                double target = byHand ? Within(handTarget) : follow.Value;
                lyricScroll.Step(target, byHand ? 18 : IslandTheme.ListSpring * 0.6, 1.0, dt);
                if (lyricScroll.IsSettled(target, 0.3)) lyricScroll.Snap(target);
                return lyricScroll.Value;
            }

            bool ScrollMoving(double? follow)
            {
                if (dragging || Math.Abs(fling) > 0) return true;
                bool byHand = !follow.HasValue || Clock - handAt < Resume;
                return !lyricScroll.IsSettled(byHand ? Within(handTarget) : follow.Value, 0.3);
            }
        }
    }
}
