// macOS-like zoom: follows the pinch 1:1, stretches like rubber past the limits and springs back on release;
// smart zoom glides with a spring. Windows sends a pinch as Ctrl+wheel with no "released" event, so a short pause ends it.

using System;
using System.Windows.Forms;

namespace MacDock
{
    sealed class ZoomFeel
    {
        readonly Func<float> get;
        readonly Action<float> set;
        readonly float min, max;
        readonly VsyncDriver driver;
        readonly FrameClock clock = new FrameClock();
        readonly Timer idle = new Timer { Interval = 130 };
        Spring spring;
        double raw;          // log of the zoom the fingers ask for, before the rubber band
        double from, to;     // log zoom, while gliding
        bool pinching, gliding;

        public bool Moving { get { return pinching || gliding; } }
        public float Progress { get; private set; } // 0..1 through a glide

        public ZoomFeel(Control owner, float min, float max, Func<float> get, Action<float> set)
        {
            this.min = min; this.max = max; this.get = get; this.set = set;
            driver = new VsyncDriver(owner, () => { if (!owner.IsDisposed) Step(); });
            idle.Tick += (s, e) => Release();
            owner.Disposed += (s, e) => { idle.Dispose(); driver.Dispose(); };
        }

        public void Wheel(int delta)
        {
            if (!pinching) { Stop(); raw = Math.Log(get()); pinching = true; }
            raw = Math.Max(Math.Log(min) - 1.5, Math.Min(Math.Log(max) + 1.5, raw + delta / 120.0 * Math.Log(1.25)));
            double low = Math.Log(min), high = Math.Log(max);
            double shown = raw < low ? low + (raw - low) * 0.3 : raw > high ? high + (raw - high) * 0.2 : raw;
            idle.Stop(); idle.Start();
            set((float)Math.Exp(shown));
        }

        void Release()
        {
            idle.Stop();
            pinching = false;
            float now = get(), rest = Math.Max(min, Math.Min(max, now));
            GlideTo(rest); // also gives the final, sharp repaint
        }

        public void GlideTo(float zoom)
        {
            idle.Stop(); pinching = false;
            from = Math.Log(get()); to = Math.Log(zoom);
            spring = new Spring(0); Progress = 0;
            if (Motion.Reduced || Math.Abs(to - from) < 0.002) { Progress = 1; gliding = false; set(zoom); return; }
            gliding = true; clock.Reset(); driver.Wake();
        }

        public void Stop() { idle.Stop(); pinching = gliding = false; driver.Sleep(); }

        void Step()
        {
            if (!gliding) { driver.Sleep(); return; }
            spring.Step(1, 18, 1, clock.Next());
            Progress = (float)Math.Min(1, spring.Value);
            if (spring.IsSettled(1, 0.003)) { Progress = 1; gliding = false; driver.Sleep(); }
            set((float)Math.Exp(from + (to - from) * Progress));
        }
    }
}
