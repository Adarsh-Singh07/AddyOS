// Pomodoro and habits as live filling rings: focus (red / break green), water (blue) and stand-up (orange).
// Shown as a Smart Stack card and as a thin ring around the idle dot. Setting (dock.txt): island-rings.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace MacDock
{
    sealed partial class IslandForm
    {
        static bool RingsOn { get { return SetCfg.GetBool("island-rings", true); } }
        static int RingsH { get { return (int)(76 * Ds); } }
        Spring ringA = new Spring(0), ringB = new Spring(0), ringC = new Spring(0);

        double PomoFraction { get { return !PomoActive || pomoTotal <= 0 ? 0 : Math.Max(0, Math.Min(1, 1 - PomoRemain / pomoTotal)); } }
        static double WaterFraction { get { return Math.Min(1.0, IslandCfg.WaterCount() / (double)IslandCfg.WaterGoal); } }
        double StandFraction
        {
            get
            {
                if (!IslandCfg.StandOn || nextStand == DateTime.MinValue) return 0;
                return Math.Max(0, Math.Min(1, 1 - (nextStand - DateTime.Now).TotalMinutes / IslandCfg.StandEvery));
            }
        }

        // The rings fill from empty each time the panel opens, then follow their values.
        bool StepRings(double dt)
        {
            if (mode != Mode.Panel) { ringA.Snap(0); ringB.Snap(0); ringC.Snap(0); return false; }
            return StepRing(ref ringA, PomoFraction, dt) | StepRing(ref ringB, WaterFraction, dt) | StepRing(ref ringC, StandFraction, dt);
        }

        static bool StepRing(ref Spring s, double to, double dt)
        {
            if (s.IsSettled(to, 0.004)) { s.Snap(to); return false; }
            s.Step(to, 9, 1.0, dt);
            return true;
        }

        void Ring(Graphics g, RectangleF r, double frac, Color c, float width, int alpha)
        {
            using (var track = new Pen(A(Color.FromArgb(55, c), alpha), width))
            using (var pen = new Pen(A(c, alpha), width) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawEllipse(track, r);
                if (frac > 0.003) g.DrawArc(pen, r, -90, (float)(360 * Math.Min(0.9999, frac)));
            }
        }

        // Idle dot: the focus session filling up, or today's water.
        void DrawIdleRing(Graphics g, RectangleF pill)
        {
            double frac; Color c;
            if (PomoActive) { frac = PomoFraction; c = pomo == PomoState.Focus ? Color.FromArgb(255, 69, 58) : Color.FromArgb(48, 209, 88); }
            else if (IslandCfg.WaterOn && IslandCfg.WaterCount() > 0) { frac = WaterFraction; c = Color.FromArgb(10, 132, 255); }
            else return;
            Ring(g, new RectangleF(pill.Left + 3, pill.Top + 3, pill.Width - 6, pill.Height - 6), frac, pomoPaused ? Color.Gray : c, 2f, 255);
        }

        void DrawRings(IslandCardContext c, RectangleF r)
        {
            Graphics g = c.G;
            ringsBand = r;
            Color red = pomo == PomoState.Break ? Color.FromArgb(48, 209, 88) : Color.FromArgb(255, 55, 95), blue = Color.FromArgb(10, 132, 255), orange = Color.FromArgb(255, 159, 10);
            float d = r.Height - 10 * c.Scale, w = d * 0.105f, gap = w + 1.5f;
            bool large = IslandCfg.TileScale > 1; // less side room: the text needs it
            float left = large ? 12 : 22;
            var o = new RectangleF(r.Left + left, r.Top + (r.Height - d) / 2f, d, d);
            o.Inflate(-w / 2f, -w / 2f);
            Ring(g, o, ringA.Value, red, w, c.Alpha);
            o.Inflate(-gap, -gap);
            Ring(g, o, ringB.Value, blue, w, c.Alpha);
            o.Inflate(-gap, -gap);
            Ring(g, o, ringC.Value, orange, w, c.Alpha);

            float tx = r.Left + left + d + (large ? 10 : 14), bw = (large ? 66 : 74) * c.Scale, right = r.Right - (large ? 12 : 18), tw = right - bw - 8 - tx, lh = (r.Height - 8 * c.Scale) / 3f, ty = r.Top + 4 * c.Scale;
            string focus = !IslandCfg.PomodoroOn ? "Focus  off" : !PomoActive ? "Focus  " + IslandCfg.FocusMin + " min" : (pomo == PomoState.Focus ? "Focus  " : "Break  ") + Clock(PomoRemain) + (pomoPaused ? "  paused" : "");
            string water = "Water  " + IslandCfg.WaterCount() + " / " + IslandCfg.WaterGoal;
            string stand = !IslandCfg.StandOn ? "Stand up  off" : pomo == PomoState.Focus ? "Stand up  after focus" : "Stand up  " + (int)Math.Ceiling(Math.Max(0, (nextStand - DateTime.Now).TotalMinutes)) + " min";
            string[] text = { focus, water, stand };
            Color[] col = { red, blue, orange };
            using (var sf = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                for (int i = 0; i < 3; i++)
                    using (var b = new SolidBrush(c.Fade(col[i])))
                        g.DrawStringAA(text[i], nameFont, b, new RectangleF(tx, ty + i * lh, tw, lh), sf);

            if (IslandCfg.PomodoroOn) CardButton(c, right, ty + lh * 0.5f, bw, lh - 2, !PomoActive ? "Start" : pomoPaused ? "Resume" : "Pause", () => { if (PomoActive) PomoTogglePause(); else PomoBegin(PomoState.Focus); });
            CardButton(c, right, ty + lh * 1.5f, bw, lh - 2, "+ Glass", () => { IslandCfg.SetWaterCount(IslandCfg.WaterCount() + 1); nextWater = DateTime.Now.AddMinutes(IslandCfg.WaterEvery); });
            if (PomoActive) CardButton(c, right, ty + lh * 2.5f, bw, lh - 2, "Stop", PomoStop);
            else CardButton(c, right, ty + lh * 2.5f, bw, lh - 2, "Stood up", () => nextStand = DateTime.Now.AddMinutes(IslandCfg.StandEvery));
        }

        void CardButton(IslandCardContext c, float right, float cy, float w, float h, string text, Action click)
        {
            var r = new Rectangle((int)(right - w), (int)(cy - h / 2), (int)w, (int)h);
            c.AddHit(r, click);
            using (var path = Layered.RoundedRect(r, r.Height / 2))
            using (var fb = new SolidBrush(c.Fade(ButtonFill(text, !PressFx.On && r.Contains(c.Cursor)))))
                c.G.FillPath(fb, path);
            using (var tb = new SolidBrush(c.Fade(ButtonInk(text))))
                ButtonLabel(c.G, text, nameFont, tb, r);
        }
    }
}
