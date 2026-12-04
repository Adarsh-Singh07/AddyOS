// macOS-style rubber band: scrolling past an end stretches the list a little, and it springs back.

using System;
using System.Windows.Forms;

namespace MacDock
{
    sealed class Rubber
    {
        readonly Control owner;
        Spring spring;
        VsyncDriver driver;
        readonly FrameClock clock = new FrameClock();
        bool running;

        public Rubber(Control owner) { this.owner = owner; owner.Disposed += (s, e) => { if (driver != null) driver.Dispose(); }; }

        // How far down to draw the list from where its scroll position puts it.
        public int Offset { get { return (int)Math.Round(spring.Value); } }

        // past: how far the wheel asked to go beyond the end (negative above the top, positive below the bottom).
        public void Pull(float past, float limit)
        {
            if (Motion.Reduced || past == 0) return;
            // The macOS band: shown = (1 - 1 / (pull * 0.55 / limit + 1)) * limit. Undo it, add this pull, apply it again.
            double part = Math.Min(0.9, Math.Abs(spring.Value) / limit);
            double pull = Math.Sign(spring.Value) * part * limit / (0.55 * (1 - part)) - past;
            spring.Value = Math.Sign(pull) * limit * (1 - 1 / (Math.Abs(pull) * 0.55 / limit + 1));
            spring.Velocity = 0;
            if (driver == null) driver = new VsyncDriver(owner, Step);
            if (!running) { running = true; clock.Reset(); }
            driver.Wake();
            owner.Invalidate();
        }

        void Step()
        {
            if (owner.IsDisposed) return;
            spring.Step(0, 16, 1, clock.Next());
            if (spring.IsSettled(0, 0.4)) { spring.Snap(0); running = false; driver.Sleep(); }
            owner.Invalidate();
        }
    }
}
