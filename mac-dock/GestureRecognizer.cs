// Turns touchpad contact frames into macOS-style gestures. Pure logic (no Windows calls), so it can be tested without a pad.
//
// Coordinates are in "pad heights": y runs 0..1 downward, x runs 0..aspect. A gesture locks to one kind once the fingers
// have clearly started to move, then reports a progress (negative when pulled back past the start) until a finger lifts.

using System;
using System.Collections.Generic;

namespace MacDock
{
    enum GestureKind { SwipeUp, SwipeDown, SwipeLeft, SwipeRight, Pinch, Spread, EdgeLeft, EdgeFromLeft } // EdgeLeft: in from the right edge, moving left

    struct Finger
    {
        public int Id; public double X, Y;
        public Finger(int id, double x, double y) { Id = id; X = x; Y = y; }
    }

    sealed class GestureRecognizer
    {
        public event Action<GestureKind, int> Began;      // kind, finger count
        public event Action<double> Changed;              // 0 = start, 1 = a full gesture
        public event Action<bool, double> Ended;          // commit, final progress
        public event Action<int, double> Missed;          // a touch with enough fingers that moved but made no gesture

        public event Action<int> Tapped;                  // 2: two-finger double-tap, 3: three-finger tap
        public event Action<double> Turned;               // two fingers turning: degrees so far, clockwise positive
        public event Action TurnEnded;

        const double TapSeconds = 0.3, TapMove = 0.03, DoubleTap = 0.45, RotateStart = 12;
        readonly Dictionary<int, Finger> landed = new Dictionary<int, Finger>();
        double tapAt, tapMove, twoTapAt = -9;
        int tapMost;
        bool tapping, turning;
        double turnBase;

        void EndTurn()
        {
            if (!turning) return;
            turning = false;
            if (TurnEnded != null) TurnEnded();
        }

        // A physical click is never a tap.
        public void Spoil() { tapMove = 1; }

        void TrackTap(IList<Finger> f, double now)
        {
            if (f.Count > 0)
            {
                if (!tapping) { tapping = true; tapAt = now; tapMost = 0; tapMove = 0; landed.Clear(); }
                tapMost = Math.Max(tapMost, f.Count);
                foreach (Finger p in f)
                {
                    Finger s;
                    if (!landed.TryGetValue(p.Id, out s)) landed[p.Id] = p;
                    else tapMove = Math.Max(tapMove, Math.Sqrt((p.X - s.X) * (p.X - s.X) + (p.Y - s.Y) * (p.Y - s.Y)));
                }
                return;
            }
            if (!tapping) return;
            tapping = false;
            bool tap = state != State.Active && state != State.Spent && now - tapAt <= TapSeconds && tapMove < TapMove;
            if (tap && tapMost == 2)
            {
                if (now - twoTapAt > DoubleTap) { twoTapAt = now; return; }
                if (Tapped != null) Tapped(2);
            }
            else if (tap && tapMost == 3 && Tapped != null) Tapped(3);
            twoTapAt = -9;
        }

        // Two fingers turning about their own middle, without travelling or pinching.
        void TrackRotate(IList<Finger> f, double travelled)
        {
            if (startSpread < 0.05 || (!turning && (travelled > 0.08 || Math.Abs(Spread(f) / startSpread - 1) > 0.18))) return;
            Finger a = f[0].Id < f[1].Id ? f[0] : f[1], b = f[0].Id < f[1].Id ? f[1] : f[0];
            Finger sa = start[a.Id], sb = start[b.Id];
            double turn = (Math.Atan2(b.Y - a.Y, b.X - a.X) - Math.Atan2(sb.Y - sa.Y, sb.X - sa.X)) * 180 / Math.PI;
            if (turn > 180) turn -= 360; else if (turn < -180) turn += 360;
            if (!turning)
            {
                if (Math.Abs(turn) < RotateStart / Sensitivity) return;
                turning = true; turnBase = turn; // starts from zero: no jump
            }
            if (Turned != null) Turned(turn - turnBase);
        }

        public double Sensitivity = 1;                   // above 1: shorter movements are enough
        public int SwipeFingers = 3;                      // 4 while three-finger drag has the three-finger movements

        const double SwipeStart = 0.05, SwipeFull = 0.32; // pad heights
        const double PinchStart = 0.14, PinchFull = 0.40; // change of the fingers' spread, as a fraction of the start
        const double EdgeZone = 0.045, EdgeReach = 0.35, EdgeStart = 0.14, EdgeSeconds = 0.7;
        const double Quiet = 0.4;                         // no frames for this long: the fingers are gone
        const double Grace = 0.07;                        // a finger may drop out this briefly during a gesture

        enum State { Idle, Watching, Active, Spent }
        State state;
        GestureKind kind;
        readonly Dictionary<int, Finger> start = new Dictionary<int, Finger>();
        double startCx, startCy, startSpread, downAt, lastAt, wholeAt;
        double progress, velocity, aspect = 1.5, travel;
        int most;                                         // the most fingers seen in this touch, and how far they moved
        bool edge, leftEdge;

        public bool IsActive { get { return state == State.Active; } }

        public void Frame(IList<Finger> f, double padAspect, double now)
        {
            if (state != State.Idle && now - lastAt > Quiet) Reset();
            if (now - lastAt > Quiet) tapping = false;
            lastAt = now;
            TrackTap(f, now);
            if (f.Count != 2 || !SameIds(f)) EndTurn();
            aspect = padAspect;
            int n = f.Count;

            if (n == 0)
            {
                if (state == State.Watching && most >= Math.Max(4, SwipeFingers) && travel >= SwipeStart && Missed != null) Missed(most, travel);
                most = 0; travel = 0;
                Finish(true); state = State.Idle; return;
            }
            if (state == State.Spent) return;
            if (state == State.Active)
            {
                // A finger that stays lifted ends the gesture, and the rest of the touch is ignored. A momentary dropout,
                // or an extra contact (a resting palm or thumb), does not.
                if (!HasStart(f))
                {
                    if (now - wholeAt > Grace) { Finish(true); state = State.Spent; }
                    return;
                }
                double dt = Math.Max(0.001, now - wholeAt);
                wholeAt = now;
                double p = Progress(Started(f));
                velocity = velocity * 0.6 + (p - progress) / dt * 0.4;
                progress = p;
                if (Changed != null) Changed(p);
                return;
            }

            if (n < 2) { state = State.Idle; return; }
            if (state == State.Idle || n != start.Count || !SameIds(f))
            {
                // Fingers still landing, or one dropping out for a moment: measure again from here.
                bool fresh = state == State.Idle || start.Count < 2;
                Baseline(f);
                if (fresh) downAt = now;
                if (n == 2)
                {
                    double right = Math.Max(f[0].X, f[1].X), left = Math.Min(f[0].X, f[1].X);
                    edge = fresh && right >= aspect * (1 - EdgeZone) && left >= aspect * (1 - EdgeReach);
                    leftEdge = fresh && left <= aspect * EdgeZone && right <= aspect * EdgeReach;
                }
                else edge = leftEdge = false;
                state = State.Watching;
                return;
            }

            double cx, cy; Centre(f, out cx, out cy);
            double dx = cx - startCx, dy = cy - startCy, d = Math.Sqrt(dx * dx + dy * dy);
            if (n >= most) { most = n; travel = Math.Max(travel, d); }

            if (n == 2)
            {
                if (edge && now - downAt <= EdgeSeconds && -dx >= EdgeStart / Sensitivity && -dx > 2 * Math.Abs(dy) && Together(f, dx / d, dy / d, d))
                {
                    wholeAt = now; Start(GestureKind.EdgeLeft, n, 1);
                }
                else if (leftEdge && now - downAt <= EdgeSeconds && dx >= EdgeStart / Sensitivity && dx > 2 * Math.Abs(dy) && Together(f, dx / d, dy / d, d))
                {
                    wholeAt = now; Start(GestureKind.EdgeFromLeft, n, 1);
                }
                else if (!edge && !leftEdge) TrackRotate(f, d);
                return;
            }

            bool together = d > 0 && Together(f, dx / d, dy / d, d);
            if (together && n >= SwipeFingers && d >= SwipeStart / Sensitivity)
            {
                GestureKind k;
                if (Math.Abs(dy) > 1.3 * Math.Abs(dx)) k = dy < 0 ? GestureKind.SwipeUp : GestureKind.SwipeDown;
                else if (Math.Abs(dx) > 1.3 * Math.Abs(dy)) k = dx < 0 ? GestureKind.SwipeLeft : GestureKind.SwipeRight;
                else return;
                kind = k; wholeAt = now; Start(k, n, Progress(f));
                return;
            }
            if (n >= 4 && !together && startSpread > 0.02)
            {
                double s = Spread(f) / startSpread - 1;
                if (Math.Abs(s) >= PinchStart / Sensitivity)
                {
                    kind = s < 0 ? GestureKind.Pinch : GestureKind.Spread; wholeAt = now; Start(kind, n, Progress(f));
                }
            }
        }

        // Called by the owner when frames stop arriving.
        public void Tick(double now)
        {
            if (state != State.Idle && now - lastAt > Quiet) Reset();
        }

        public void Reset()
        {
            Finish(false);
            state = State.Idle;
            tapping = false;
            EndTurn();
            start.Clear();
            most = 0; travel = 0;
        }

        void Start(GestureKind k, int fingers, double p)
        {
            kind = k; state = State.Active; progress = p; velocity = 0;
            if (Began != null) Began(k, fingers);
            if (Changed != null) Changed(p);
        }

        void Finish(bool lifted)
        {
            if (state != State.Active) return;
            state = State.Spent;
            // Moving between apps takes only a short swipe.
            bool sideways = kind == GestureKind.SwipeLeft || kind == GestureKind.SwipeRight;
            bool commit = lifted && (kind == GestureKind.EdgeLeft || kind == GestureKind.EdgeFromLeft
                || (velocity > -0.8 && (progress >= (sideways ? 0.25 : 0.45) || (velocity > (sideways ? 0.6 : 1.2) && progress > (sideways ? 0.04 : 0.08)))));
            if (Ended != null) Ended(commit, progress);
        }

        void Baseline(IList<Finger> f)
        {
            start.Clear();
            foreach (Finger p in f) start[p.Id] = p;
            Centre(f, out startCx, out startCy);
            startSpread = Spread(f);
        }

        bool SameIds(IList<Finger> f)
        {
            foreach (Finger p in f) if (!start.ContainsKey(p.Id)) return false;
            return true;
        }

        bool HasStart(IList<Finger> f)
        {
            int found = 0;
            foreach (Finger p in f) if (start.ContainsKey(p.Id)) found++;
            return found == start.Count;
        }

        List<Finger> Started(IList<Finger> f)
        {
            var l = new List<Finger>();
            foreach (Finger p in f) if (start.ContainsKey(p.Id)) l.Add(p);
            return l;
        }

        // Every finger moves the same way (a swipe), unlike a pinch where the thumb stays or goes the other way. Loose
        // enough for a thumb that trails the other fingers.
        bool Together(IList<Finger> f, double ux, double uy, double d)
        {
            foreach (Finger p in f)
            {
                Finger s = start[p.Id];
                if ((p.X - s.X) * ux + (p.Y - s.Y) * uy < 0.2 * d) return false;
            }
            return true;
        }

        double Progress(IList<Finger> f)
        {
            double cx, cy; Centre(f, out cx, out cy);
            double v;
            switch (kind)
            {
                case GestureKind.SwipeUp: v = (startCy - cy) / SwipeFull; break;
                case GestureKind.SwipeDown: v = (cy - startCy) / SwipeFull; break;
                case GestureKind.SwipeLeft: v = (startCx - cx) / SwipeFull; break;
                case GestureKind.SwipeRight: v = (cx - startCx) / SwipeFull; break;
                case GestureKind.Pinch: v = (1 - Spread(f) / startSpread) / PinchFull; break;
                case GestureKind.Spread: v = (Spread(f) / startSpread - 1) / PinchFull; break;
                case GestureKind.EdgeFromLeft: v = (cx - startCx) / SwipeFull; break;
                default: v = (startCx - cx) / SwipeFull; break;
            }
            return Math.Max(-0.2, Math.Min(1, v * Sensitivity));
        }

        static void Centre(IList<Finger> f, out double x, out double y)
        {
            x = 0; y = 0;
            foreach (Finger p in f) { x += p.X; y += p.Y; }
            x /= f.Count; y /= f.Count;
        }

        static double Spread(IList<Finger> f)
        {
            double cx, cy; Centre(f, out cx, out cy);
            double sum = 0;
            foreach (Finger p in f) sum += Math.Sqrt((p.X - cx) * (p.X - cx) + (p.Y - cy) * (p.Y - cy));
            return sum / f.Count;
        }
    }
}
