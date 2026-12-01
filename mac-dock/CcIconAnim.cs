// macOS-style motion for Control Center icons: a short animation when a toggle is clicked, a press-in while the mouse is
// held, and slider icons that follow their level. Timed by the clock, so it runs at whatever rate the panel redraws.
// State is kept here, keyed by tile, so a background refresh that rebuilds the rows doesn't cut an animation short.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace MacDock
{
    static partial class CcGlyphs
    {
        const double PlayMs = 550, PressInMs = 90, PressOutMs = 260;

        struct Play { public long Start; public bool On; }
        static readonly Dictionary<string, Play> plays = new Dictionary<string, Play>();
        static string pressKey;
        static long pressAt, releaseAt;
        static float releaseFrom = 1f;

        public static bool IconAnimOn { get { return !Motion.Reduced && SetCfg.GetBool("cc-icon-animation", true); } }

        static double Since(long start) { return (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency; }

        // A tile was clicked: animate its icon toward the new state.
        public static void Animate(string glyph, bool on)
        {
            if (glyph != null && IconAnimOn) plays[glyph] = new Play { Start = Stopwatch.GetTimestamp(), On = on };
        }

        public static void Press(string key)
        {
            if (key == null || !IconAnimOn) return;
            pressKey = key; pressAt = Stopwatch.GetTimestamp(); releaseAt = 0;
        }

        public static void Release()
        {
            if (pressKey == null || releaseAt != 0) return;
            releaseFrom = PressScale(pressKey);
            releaseAt = Stopwatch.GetTimestamp();
        }

        // Size of a tile's icon: eases in while held, springs back (slightly past full size) on release.
        public static float PressScale(string key)
        {
            if (key == null || key != pressKey) return 1f;
            if (releaseAt == 0) return (float)(1 - 0.12 * Out(Since(pressAt) / PressInMs));
            double t = Math.Min(1, Since(releaseAt) / PressOutMs);
            return (float)(releaseFrom + (1 - releaseFrom) * Out(t) + 0.05 * Math.Sin(Math.PI * t));
        }

        // True while something still has to be redrawn; finished animations are dropped here.
        public static bool IconsMoving
        {
            get
            {
                List<string> done = null;
                foreach (var p in plays) if (Since(p.Value.Start) >= PlayMs) (done ?? (done = new List<string>())).Add(p.Key);
                if (done != null) foreach (string k in done) plays.Remove(k);
                if (pressKey != null && releaseAt != 0 && Since(releaseAt) >= PressOutMs) pressKey = null;
                bool pressing = pressKey != null && (releaseAt != 0 || Since(pressAt) < PressInMs);
                return plays.Count > 0 || pressing;
            }
        }

        static double Out(double t) { double u = 1 - Math.Max(0, Math.Min(1, t)); return 1 - u * u * u; }
        static double Back(double t) { double u = Math.Max(0, Math.Min(1, t)) - 1; return 1 + u * u * (2.7 * u + 1.7); }

        // A tile's icon: the still glyph, or the current frame of its click animation.
        public static void DrawTileIcon(Graphics g, string name, float cx, float cy, float scale, Color c)
        {
            string drawn = name == "bluetooth" ? "bluetooth.tile" : name;
            Play play;
            double t = plays.TryGetValue(name ?? "", out play) ? Since(play.Start) / PlayMs : 1;
            if (t >= 1) { Draw(g, drawn, cx, cy, scale, c); return; }
            t = Math.Max(0, t);
            if (name == "mute" && play.On) { DrawAnimated(g, "mute", cx, cy, scale, c, Out(t)); return; } // the slash draws itself

            GraphicsState state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TranslateTransform(cx, cy);
            g.ScaleTransform(scale, scale);
            using (var b = new SolidBrush(c))
            using (var p = new Pen(c, 1.9f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                float pop = (float)(1 - 0.2 * Math.Sin(Math.PI * 2 * t) * (1 - t)); // dips, then overshoots
                switch (name)
                {
                    case "wifi": // the fan fills from the dot outwards
                        p.Width = 2.9f;
                        using (var dot = new SolidBrush(Lit(c, t, 0))) g.FillPie(dot, -4.4f, 2.4f, 8.8f, 8.8f, 225, 90);
                        p.Color = Lit(c, t, 1); Arc(g, p, 0, 6.8f, 8.1f, 225, 90);
                        p.Color = Lit(c, t, 2); Arc(g, p, 0, 6.8f, 13.2f, 225, 90);
                        break;
                    case "airdrop":
                    case "localsend": // AirDrop: a ripple runs out through the rings
                    {
                        using (var dot = new SolidBrush(Lit(c, t, 0))) g.FillEllipse(dot, -1.2f, -1.2f, 2.4f, 2.4f);
                        float[][] ring = { new[] { 2.9f, 145f, 250f }, new[] { 6.5f, 134f, 272f }, new[] { 10.2f, 128f, 284f } };
                        for (int i = 0; i < 3; i++)
                        {
                            p.Width = 1.8f; p.Color = Lit(c, t, i + 0.5);
                            float swell = 1f + 0.14f * (float)Math.Sin(Math.PI * Clamp01((t - i * 0.16) / 0.45));
                            Arc(g, p, 0, 0, ring[i][0] * swell, ring[i][1], ring[i][2]);
                        }
                        break;
                    }
                    case "bluetooth": // pulse with a ring spreading from it
                    {
                        float k = (float)Out(t), r = 7f + 8f * k;
                        p.Width = 1.2f; p.Color = Fade(c, 0.7f * (1 - k));
                        g.DrawEllipse(p, -r, -r, r * 2, r * 2);
                        float s = 1f + 0.2f * (float)Math.Sin(Math.PI * Math.Min(1, t / 0.6));
                        g.ScaleTransform(s, s);
                        p.Color = c;
                        Paint(g, drawn, b, p);
                        break;
                    }
                    case "dark": // the half disc turns over
                        g.RotateTransform((float)((play.On ? -180 : 180) * (1 - Back(t))));
                        Paint(g, name, b, p);
                        break;
                    case "moon": // swings up into its resting angle
                    {
                        float s = play.On ? (float)(0.65 + 0.35 * Back(t)) : pop;
                        g.RotateTransform((float)(play.On ? -75 * (1 - Back(t)) : 35 * Math.Sin(Math.PI * t) * (1 - t)));
                        g.ScaleTransform(s, s);
                        Paint(g, name, b, p);
                        break;
                    }
                    case "warm": // the rays turn and grow
                    {
                        float k = (float)Out(t);
                        g.RotateTransform((play.On ? 90f : -90f) * k);
                        Sun(g, b, p, 4.6f, 7.5f, 7.6f + 2.3f * k);
                        break;
                    }
                    case "airplane": // flies in from the left
                        if (play.On)
                        {
                            float k = (float)Out(t);
                            g.TranslateTransform(-16f * (1 - k), 0);
                            using (var fb = new SolidBrush(Fade(c, k)))
                            using (var fp = new Pen(fb.Color, 1.9f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                                Paint(g, name, fb, fp);
                        }
                        else { g.ScaleTransform(pop, pop); Paint(g, name, b, p); }
                        break;
                    case "rec": // the record dot grows into the ring
                    {
                        p.Width = 1.8f;
                        g.DrawEllipse(p, -9.6f, -9.6f, 19.2f, 19.2f);
                        float r = 5.6f * (float)(0.35 + 0.65 * Back(t));
                        g.FillEllipse(b, -r, -r, r * 2, r * 2);
                        break;
                    }
                    default:
                        g.ScaleTransform(pop, pop);
                        Paint(g, drawn, b, p);
                        break;
                }
            }
            g.Restore(state);
        }

        // Part i of a staggered fill: faint until its turn, then full.
        static Color Lit(Color c, double t, double i) { return Fade(c, 0.28f + 0.72f * (float)Out((t - i * 0.18) / 0.4)); }

        // The icon after a slider: speaker waves or sun rays that follow the level.
        public static void DrawLevelIcon(Graphics g, bool sun, float cx, float cy, float scale, Color c, double level)
        {
            level = Math.Max(0, Math.Min(1, level));
            if (!IconAnimOn) Draw(g, sun ? "warm" : "speakerwave", cx, cy, scale, c);
            else DrawAnimated(g, sun ? "sun" : "speaker", cx, cy, scale, c, sun ? level : level * 3);
        }
    }
}
