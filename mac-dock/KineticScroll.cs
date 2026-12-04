// Scrolling for the Settings window, after Launchpad's (LaunchpadMotion.cs), tuned to feel like macOS: a mouse notch
// glides, a precision touchpad is followed (its own inertia included), and past an end the content stretches softly
// and eases back once. Every spring is critically damped, so nothing wobbles.

using System;

namespace MacDock
{
    sealed class KineticScroll
    {
        const int GestureGapMs = 180;
        const double Notches = 12; // soft enough that separate wheel notches run together instead of pulsing
        const double Back = 12; // rad/s of the return from a stretch: about 0.4 s
        readonly Func<double> max, room; // the last offset; the view height
        Spring spring = new Spring(0); // a struct: not readonly
        bool touch, following;
        int tick = Environment.TickCount - 10000, fading, edgeSpent;
        double pull, lastPush, omega = Notches;

        public double Goal { get; private set; }
        public double Value { get { return spring.Value; } } // may be past an end while stretched

        public KineticScroll(Func<double> max, Func<double> room) { this.max = max; this.room = room; }

        double Clamp(double v) { return Math.Max(0, Math.Min(Math.Max(0, max()), v)); }

        // Stops where it is told to.
        public void Jump(double v) { spring.Snap(v); Goal = v; following = false; edgeSpent = 0; }

        public void Glide(double goal) { Glide(Clamp(goal), Notches); }

        void Glide(double goal, double w) { following = false; omega = w; Goal = goal; }

        // A raw wheel delta; positive scrolls towards the top. unit: offset units per delta unit.
        public void Wheel(int delta, double unit = 1)
        {
            if (delta == 0 || max() <= 0) return;
            int now = Environment.TickCount;
            if (unchecked(now - tick) > GestureGapMs) { touch = false; edgeSpent = 0; lastPush = 0; }
            tick = now;
            if (delta % 120 != 0) touch = true;
            if (touch) Touch(-delta * unit); else Notch(-delta * 0.9 * unit);
        }

        void Notch(double move)
        {
            double want = Clamp(Goal) + move, goal = Clamp(want);
            // Past an end: a short, soft push beyond it.
            if (want != goal) spring.Velocity = Math.Sign(want - goal) * Math.Min(500, Math.Abs(want - goal) * 6);
            edgeSpent = 0;
            Glide(goal, want != goal ? Back : Notches);
        }

        // Windows sends a touchpad's inertia as more wheel messages with no "fingers lifted" signal: shrinking deltas
        // past an end are taken as that inertia, so the stretch lets go once and ignores the rest of the stream.
        void Touch(double move)
        {
            int dir = Math.Sign(move);
            if (edgeSpent == dir) return;
            edgeSpent = 0;
            double size = Math.Abs(move);
            // Inertia is uneven: equal or slightly larger deltas don't restart the count, only a real push does.
            if (size < lastPush) fading++; else if (size > lastPush * 1.25) fading = 0;
            lastPush = size;
            if (!following) { pull = Unstretch(spring.Value); fading = 0; }
            bool wasInside = pull == Clamp(pull);
            pull += move;
            double edge = Clamp(pull);
            if (pull != edge && Math.Sign(pull - edge) == dir && fading >= 3)
            {
                // Coasting into an end: one bounce at the speed it arrived with.
                if (wasInside) spring.Velocity = dir * Math.Min(1200, Math.Max(Math.Abs(spring.Velocity), size * 60));
                edgeSpent = dir;
                Glide(edge, Back);
                return;
            }
            following = true;
            Goal = Stretch(pull);
        }

        // One frame. False once it has come to rest.
        public bool Step(double dt)
        {
            if (following)
            {
                // The stiff follow evens out the touchpad's uneven message timing without trailing the fingers.
                if (unchecked(Environment.TickCount - tick) <= 80) { spring.Step(Goal, 28, 1, dt); return true; }
                double edge = Clamp(Goal);
                Glide(edge, spring.Value != Clamp(spring.Value) ? Back : Notches); // silence: the fingers left
            }
            if (spring.IsSettled(Goal, 0.3)) { spring.Snap(Goal); return false; }
            spring.Step(Goal, omega, 1, dt);
            if (!spring.IsSettled(Goal, 0.3)) return true;
            spring.Snap(Goal);
            return false;
        }

        // The macOS rubber band: it resists more the further it is pulled, and never passes a third of the view.
        double Reach { get { return Math.Max(1, room() / 3); } }

        double Stretch(double v)
        {
            double edge = Clamp(v), over = v - edge, r = Reach;
            return over == 0 ? v : edge + Math.Sign(over) * r * (1 - 1 / (Math.Abs(over) * 0.45 / r + 1));
        }

        double Unstretch(double shown)
        {
            double edge = Clamp(shown), over = shown - edge, r = Reach;
            double part = Math.Min(0.9, Math.Abs(over) / r);
            return over == 0 ? shown : edge + Math.Sign(over) * part * r / (0.45 * (1 - part));
        }
    }
}
