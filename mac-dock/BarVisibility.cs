// Status bar visibility (Settings > Menu bar > Status bar): always shown, auto-hidden (slides up and comes back when the
// pointer rests on the top screen edge, as on macOS) or off. Only "always" reserves screen space for maximized windows.

using System;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class TopBar
    {
        enum BarMode { Always, Auto, Off }

        const int RevealMs = 180, RevealFullscreenMs = 500, HideMs = 350;

        BarMode barMode = ReadBarMode();
        Spring barSlide; // 1 = fully on screen, 0 = slid away above the top edge
        double barSlideTo;
        VsyncDriver barDriver;
        readonly FrameClock barClock = new FrameClock();
        Timer edgeTimer;
        int edgeSince, leaveSince; // Environment.TickCount; 0 = not counting
        bool wasFullscreen;

        static BarMode ReadBarMode()
        {
            return !SetCfg.GetBool("bar-show", true) ? BarMode.Off : SetCfg.GetBool("bar-autohide", false) ? BarMode.Auto : BarMode.Always;
        }

        // False while the user's setting keeps the bar away, so the watchdog must not show it.
        internal bool StaysVisible { get { return barMode == BarMode.Always; } }

        // Rows of the bar currently above the screen edge.
        int SlidRows { get { return Math.Max(0, Math.Min(BarHeight, (int)Math.Round((1 - barSlide.Value) * BarHeight))); } }

        // Settings changed: apply at once instead of on the next tick.
        internal static void VisibilityNow()
        {
            foreach (Form f in Application.OpenForms)
            {
                TopBar b = f as TopBar;
                if (b != null) { b.BeginInvoke(new Action(b.SyncVisibility)); return; }
            }
        }

        void InitVisibility()
        {
            barSlideTo = barMode == BarMode.Always ? 1 : 0;
            barSlide.Snap(barSlideTo);
            WatchEdge(barMode == BarMode.Auto);
        }

        void SyncVisibility()
        {
            BarMode want = ReadBarMode();
            if (want == barMode) return;
            barMode = want;
            Program.Log("BAR mode " + want);
            edgeSince = leaveSince = 0;
            WatchEdge(want == BarMode.Auto);
            if (want == BarMode.Always)
            {
                ReserveScreenSpace();
                if (!Fullscreen.Active) SlideBar(true);
                return;
            }
            ReleaseScreenSpace();
            if (want == BarMode.Off) { CloseMenu(); ClosePanel(); SlideBar(false); }
            // Auto: the edge watch slides it away once the pointer has left it.
        }

        void WatchEdge(bool on)
        {
            if (on && edgeTimer == null)
            {
                edgeTimer = new Timer { Interval = 40 };
                edgeTimer.Tick += (s, e) => { try { EdgeTick(); } catch (Exception ex) { Program.Log(ex); } };
            }
            if (edgeTimer != null) edgeTimer.Enabled = on;
        }

        void EdgeTick()
        {
            NativeMethods.POINT p;
            NativeMethods.GetCursorPos(out p);
            System.Drawing.Rectangle s = BarScreen().Bounds;
            bool inX = p.X >= s.Left && p.X < s.Right;
            // A menu, panel, editor or icon drag belonging to the bar keeps it (and brings it back, e.g. a gesture opening Control Center).
            bool held = popup != null || panel != null || CcEditor.Active || dragId != null || liftId != null;
            int now = Environment.TickCount | 1;

            if (barSlideTo < 1)
            {
                bool edge = inX && p.Y >= s.Top && p.Y <= s.Top + 1 && Control.MouseButtons == MouseButtons.None
                    && !IslandForm.OwnsTop(p.X) && !Fullscreen.Exclusive();
                if (held) { edgeSince = 0; SlideBar(true); }
                else if (!edge) edgeSince = 0;
                else if (edgeSince == 0) edgeSince = now;
                else if (unchecked(now - edgeSince) >= (Fullscreen.Active ? RevealFullscreenMs : RevealMs)) { edgeSince = 0; SlideBar(true); }
                return;
            }

            bool over = inX && p.Y >= s.Top && p.Y < s.Top + BarHeight + 4;
            if (held || over) leaveSince = 0;
            else if (leaveSince == 0) leaveSince = now;
            else if (unchecked(now - leaveSince) >= HideMs) { leaveSince = 0; SlideBar(false); }
        }

        // Entering or leaving a fullscreen app. Returns true while the bar has nothing to do (the old "step aside").
        bool FullscreenStep()
        {
            bool away = Fullscreen.Active;
            bool entered = away && !wasFullscreen;
            wasFullscreen = away;
            if (barMode == BarMode.Always)
            {
                if (away && Visible) { CloseMenu(); ClosePanel(); Hide(); }
                else if (!away && !Visible) { barSlideTo = 1; barSlide.Snap(1); lastKey = null; Redraw(); Show(); }
                return away;
            }
            if (entered) { CloseMenu(); ClosePanel(); barSlideTo = 0; barSlide.Snap(0); }
            if (barSlideTo == 0 && barSlide.Value == 0 && Visible) Hide();
            return false; // hidden by choice: the status polls keep running for the island and panels
        }

        void SlideBar(bool show)
        {
            double to = show ? 1 : 0;
            if (barSlideTo == to && (show ? Visible && barSlide.Value == 1 : !Visible)) return;
            if (barSlideTo != to && barMode == BarMode.Auto) Program.Log("BAR " + (show ? "reveal" : "hide") + (Fullscreen.Active ? " over fullscreen" : ""));
            barSlideTo = to;
            if (show && !Visible)
            {
                lastKey = null;
                Redraw(); // current content, still at the slid position
            }
            if (Motion.Reduced || (!show && !Visible)) { barSlide.Snap(to); ApplySlide(); return; }
            if (barDriver == null) barDriver = new VsyncDriver(this, SlideStep);
            if (!barDriver.Active) barClock.Reset();
            barDriver.Wake();
        }

        void SlideStep()
        {
            barSlide.Step(barSlideTo, 30, 1.0, barDriver.Frame(barClock.Next()));
            PopAnim.Touch();
            if (barSlide.IsSettled(barSlideTo, 0.01)) { barSlide.Snap(barSlideTo); barDriver.Sleep(); }
            ApplySlide();
        }

        void ApplySlide()
        {
            if (barSlideTo == 0 && barSlide.Value == 0) { if (Visible) Hide(); return; }
            Present();
            if (!Visible && barSlideTo == 1) { Show(); DockForm.KeepOnTop(this); }
        }

        void Present()
        {
            int rows = SlidRows;
            if (surface == null || rows >= BarHeight) return;
            LiveBlur.Set(this, new GlassShape(new System.Drawing.RectangleF(0, 0, Width, BarHeight), 0));
            surface.PresentFrom(Handle, Left, BarScreen().Bounds.Top, rows);
        }

        void DisposeVisibility()
        {
            if (edgeTimer != null) edgeTimer.Dispose();
            if (barDriver != null) barDriver.Dispose();
        }
    }
}
