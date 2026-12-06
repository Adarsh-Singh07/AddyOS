using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace AddyOS
{
    static class TrafficLights
    {
        public const float Radius = 6f;
        public const float Pitch = 20f;

        static readonly Color[] FillColors =
        {
            Color.FromArgb(255, 95, 87),   // Red - Close
            Color.FromArgb(254, 188, 46),  // Yellow - Minimize
            Color.FromArgb(40, 200, 64)    // Green - Zoom / Maximize
        };

        static readonly Color[] EdgeColors =
        {
            Color.FromArgb(224, 68, 62),
            Color.FromArgb(222, 161, 35),
            Color.FromArgb(26, 171, 41)
        };

        static readonly Color[] GlyphColors =
        {
            Color.FromArgb(190, 77, 0, 0),
            Color.FromArgb(190, 110, 70, 0),
            Color.FromArgb(190, 0, 82, 16)
        };

        public static void Draw(Graphics g, float startX, float cy, bool groupHovered, int hoveredIndex, bool activeWindow)
        {
            for (int i = 0; i < 3; i++)
            {
                float cx = startX + i * Pitch;
                var circle = new RectangleF(cx - Radius, cy - Radius, Radius * 2f, Radius * 2f);
                Color fill = activeWindow ? FillColors[i] : Color.FromArgb(165, 118, 118, 124);
                Color edge = activeWindow ? EdgeColors[i] : Color.FromArgb(180, 92, 92, 98);

                using (var fb = new SolidBrush(fill))
                using (var ep = new Pen(edge, 1f))
                {
                    g.FillEllipse(fb, circle);
                    g.DrawEllipse(ep, circle);
                }

                if (groupHovered)
                {
                    Color gc = i == hoveredIndex ? Color.FromArgb(230, GlyphColors[i].R, GlyphColors[i].G, GlyphColors[i].B) : GlyphColors[i];
                    using (var gp = new Pen(gc, 1.35f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    {
                        if (i == 0)
                        {
                            float d = 2.6f;
                            g.DrawLine(gp, cx - d, cy - d, cx + d, cy + d);
                            g.DrawLine(gp, cx + d, cy - d, cx - d, cy + d);
                        }
                        else if (i == 1)
                        {
                            float d = 3.1f;
                            g.DrawLine(gp, cx - d, cy, cx + d, cy);
                        }
                        else
                        {
                            float d = 2.8f;
                            g.DrawLine(gp, cx - d, cy, cx + d, cy);
                            g.DrawLine(gp, cx, cy - d, cx, cy + d);
                        }
                    }
                }
            }
        }

        public static int HitTest(Point pt, float startX, float cy)
        {
            for (int i = 0; i < 3; i++)
            {
                float dx = pt.X - (startX + i * Pitch);
                float dy = pt.Y - cy;
                if (dx * dx + dy * dy <= (Radius + 3f) * (Radius + 3f))
                    return i;
            }
            return -1;
        }

        public static bool GroupContains(Point pt, float startX, float cy)
        {
            var box = new RectangleF(startX - Radius - 4f, cy - Radius - 4f, Pitch * 2f + Radius * 2f + 8f, Radius * 2f + 8f);
            return box.Contains(pt);
        }
    }

    sealed class TrafficLightOverlay : Form
    {
        const uint WINEVENT_OUTOFCONTEXT = 0x0000;
        const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
        const uint EVENT_SYSTEM_MOVESIZESTART = 0x000A;
        const uint EVENT_SYSTEM_MOVESIZEEND = 0x000B;
        const uint EVENT_SYSTEM_MINIMIZESTART = 0x0016;
        const uint EVENT_SYSTEM_MINIMIZEEND = 0x0017;
        const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B;

        const int GWL_STYLE = -16;
        const int GWL_EXSTYLE = -20;
        const int WS_CAPTION = 0x00C00000;
        const int WS_EX_TOOLWINDOW = 0x00000080;
        const int WS_EX_LAYERED = 0x00080000;
        const int WS_EX_NOACTIVATE = 0x08000000;
        const int WS_EX_TOPMOST = 0x00000008;
        const int WM_MOUSEACTIVATE = 0x0021;
        const int MA_NOACTIVATE = 3;

        const uint WM_SYSCOMMAND = 0x0112;
        static readonly IntPtr SC_MINIMIZE = new IntPtr(0xF020);
        static readonly IntPtr SC_MAXIMIZE = new IntPtr(0xF030);
        static readonly IntPtr SC_RESTORE = new IntPtr(0xF120);
        static readonly IntPtr SC_CLOSE = new IntPtr(0xF060);

        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int Left, Top, Right, Bottom; }

        delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc, WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hWinEventHook);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int idx);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int val, int size);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT rect, int size);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr dc, int x, int y);

        static TrafficLightOverlay instance;

        public static bool Enabled
        {
            get { return SetCfg.GetBool("traffic-lights-overlay", true); }
        }

        public static bool TopRight
        {
            get { return SetCfg.Get("traffic-lights-pos") != "left"; }
        }

        public static void Start()
        {
            if (instance != null && !instance.IsDisposed) return;
            instance = new TrafficLightOverlay();
            instance.Show();
            instance.SyncTarget();
        }

        public static void RefreshConfig()
        {
            if (instance != null && !instance.IsDisposed && instance.IsHandleCreated)
                instance.BeginInvoke((Action)(() => instance.SyncTarget()));
        }

        public static IntPtr OverlayHandle
        {
            get { return instance != null && !instance.IsDisposed && instance.IsHandleCreated ? instance.Handle : IntPtr.Zero; }
        }

        readonly uint selfPid = (uint)Process.GetCurrentProcess().Id;
        Surface surface;
        readonly System.Windows.Forms.Timer guardTimer;
        WinEventDelegate hookProc;
        IntPtr hookFg, hookMove, hookLoc, hookMin;
        IntPtr targetHwnd;
        Color sampledBg = Color.FromArgb(24, 26, 32);
        bool movingOrSizing;
        bool groupHovered;
        int hoveredIdx = -1;

        const int CoverW = 138;
        const int CoverH = 30;
        const int PillW = 70;
        const int PillH = 24;

        TrafficLightOverlay()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Size = new Size(CoverW, CoverH);
            surface = new Surface(CoverW, CoverH);

            hookProc = OnWinEvent;
            hookFg = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, hookProc, 0, 0, WINEVENT_OUTOFCONTEXT);
            hookMove = SetWinEventHook(EVENT_SYSTEM_MOVESIZESTART, EVENT_SYSTEM_MOVESIZEEND, IntPtr.Zero, hookProc, 0, 0, WINEVENT_OUTOFCONTEXT);
            hookMin = SetWinEventHook(EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZEEND, IntPtr.Zero, hookProc, 0, 0, WINEVENT_OUTOFCONTEXT);
            hookLoc = SetWinEventHook(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE, IntPtr.Zero, hookProc, 0, 0, WINEVENT_OUTOFCONTEXT);

            guardTimer = new System.Windows.Forms.Timer { Interval = 250 };
            guardTimer.Tick += (s, e) => SyncTarget();
            guardTimer.Start();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_MOUSEACTIVATE) { m.Result = (IntPtr)MA_NOACTIVATE; return; }
            base.WndProc(ref m);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            guardTimer.Dispose();
            if (hookFg != IntPtr.Zero) UnhookWinEvent(hookFg);
            if (hookMove != IntPtr.Zero) UnhookWinEvent(hookMove);
            if (hookMin != IntPtr.Zero) UnhookWinEvent(hookMin);
            if (hookLoc != IntPtr.Zero) UnhookWinEvent(hookLoc);
            surface.Dispose();
            base.OnFormClosed(e);
        }

        void OnWinEvent(IntPtr hHook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (evt == EVENT_SYSTEM_MOVESIZESTART) { movingOrSizing = true; HideOverlay(); return; }
            if (evt == EVENT_SYSTEM_MOVESIZEEND) { movingOrSizing = false; SyncTarget(); return; }
            if (evt == EVENT_OBJECT_LOCATIONCHANGE)
            {
                if (idObject != 0 || hwnd == IntPtr.Zero || hwnd != targetHwnd) return;
            }
            SyncTarget();
        }

        void HideOverlay()
        {
            targetHwnd = IntPtr.Zero;
            if (Visible) SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0080 | 0x0001 | 0x0002 | 0x0010 | 0x0004); // SWP_HIDEWINDOW
        }

        bool IsEligibleWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || hwnd == Handle || !IsWindow(hwnd) || !IsWindowVisible(hwnd) || IsIconic(hwnd)) return false;
            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            if (pid == selfPid) return false;

            int cloaked = 0;
            if (DwmGetWindowAttribute(hwnd, 14, out cloaked, 4) == 0 && cloaked != 0) return false;

            int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
            if ((ex & WS_EX_TOOLWINDOW) != 0) return false;

            int style = GetWindowLong(hwnd, GWL_STYLE);
            if ((style & WS_CAPTION) != WS_CAPTION) return false;

            var cls = new StringBuilder(64);
            GetClassName(hwnd, cls, cls.Capacity);
            string c = cls.ToString();
            if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd" || c == "Windows.UI.Core.CoreWindow" || c == "#32768" || c == "MultitaskingViewFrame")
                return false;

            return true;
        }

        void SyncTarget()
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (!Enabled || movingOrSizing || Fullscreen.Active)
            {
                HideOverlay();
                return;
            }

            IntPtr fg = Win32.GetForegroundWindow();
            if (!IsEligibleWindow(fg))
            {
                HideOverlay();
                return;
            }

            RECT r;
            if (DwmGetWindowAttribute(fg, 9, out r, 16) != 0)
            {
                if (!GetWindowRect(fg, out r)) { HideOverlay(); return; }
            }

            int rw = r.Right - r.Left, rh = r.Bottom - r.Top;
            if (rw < 360 || rh < 240)
            {
                HideOverlay();
                return;
            }

            targetHwnd = fg;
            bool coverMode = TopRight;
            int w = coverMode ? CoverW : PillW;
            int h = coverMode ? CoverH : PillH;
            int x = coverMode ? r.Right - CoverW - 1 : r.Left + 10;
            int y = coverMode ? r.Top + 1 : r.Top + 7;

            if (coverMode)
                sampledBg = SampleTitlebarColor(r.Right - CoverW - 10, r.Top + 12);

            if (surface == null || surface.Width != w || surface.Height != h)
            {
                if (surface != null) surface.Dispose();
                surface = new Surface(w, h);
            }

            if (Left != x || Top != y || Width != w || Height != h)
                SetBounds(x, y, w, h);

            SetWindowPos(Handle, new IntPtr(-1), x, y, w, h, 0x0010 | 0x0040); // HWND_TOPMOST | SWP_NOACTIVATE | SWP_SHOWWINDOW
            Redraw();
        }

        static Color SampleTitlebarColor(int sx, int sy)
        {
            IntPtr hdc = IntPtr.Zero;
            try
            {
                hdc = GetDC(IntPtr.Zero);
                if (hdc != IntPtr.Zero)
                {
                    uint raw = GetPixel(hdc, sx, sy);
                    if (raw != 0xFFFFFFFFu)
                    {
                        int r = (int)(raw & 0xFF);
                        int g = (int)((raw >> 8) & 0xFF);
                        int b = (int)((raw >> 16) & 0xFF);
                        return Color.FromArgb(255, r, g, b);
                    }
                }
            }
            catch { }
            finally { if (hdc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, hdc); }
            return Theme.Light ? Color.FromArgb(242, 242, 246) : Color.FromArgb(28, 30, 36);
        }

        float LightsStartX() { return TopRight ? CoverW - 64f : 15f; }
        float LightsCenterY() { return Height / 2f; }

        void Redraw()
        {
            if (!IsHandleCreated || IsDisposed || surface == null) return;
            using (Graphics g = surface.Begin())
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                if (TopRight)
                {
                    // Seamless cover plate directly over Windows caption buttons (- [] x).
                    var plate = new RectangleF(0f, 0f, Width, Height);
                    using (var path = Layered.RoundedRect(plate, 6f))
                    using (var bg = new SolidBrush(sampledBg))
                        g.FillPath(bg, path);
                }
                else
                {
                    var pill = new RectangleF(1f, 1f, Width - 2f, Height - 2f);
                    using (var path = Layered.RoundedRect(pill, pill.Height / 2f))
                    using (var bg = new SolidBrush(Color.FromArgb(groupHovered ? 168 : 112, 24, 28, 36)))
                    using (var rim = new Pen(Color.FromArgb(groupHovered ? 72 : 42, 255, 255, 255), 1f))
                    {
                        g.FillPath(bg, path);
                        g.DrawPath(rim, path);
                    }
                }
                bool activeWin = targetHwnd != IntPtr.Zero && Win32.GetForegroundWindow() == targetHwnd;
                TrafficLights.Draw(g, LightsStartX(), LightsCenterY(), groupHovered, hoveredIdx, activeWin);
            }
            surface.Present(Handle, Left, Top);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            float sx = LightsStartX(), cy = LightsCenterY();
            bool grp = TrafficLights.GroupContains(e.Location, sx, cy);
            int idx = TrafficLights.HitTest(e.Location, sx, cy);
            if (grp != groupHovered || idx != hoveredIdx)
            {
                groupHovered = grp;
                hoveredIdx = idx;
                Cursor = idx >= 0 ? Cursors.Hand : Cursors.Default;
                Redraw();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (groupHovered || hoveredIdx >= 0)
            {
                groupHovered = false;
                hoveredIdx = -1;
                Cursor = Cursors.Default;
                Redraw();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || targetHwnd == IntPtr.Zero || !IsWindow(targetHwnd)) return;
            int idx = TrafficLights.HitTest(e.Location, LightsStartX(), LightsCenterY());
            if (idx == 0)
                Win32.PostMessage(targetHwnd, WM_SYSCOMMAND, SC_CLOSE, IntPtr.Zero);
            else if (idx == 1)
                Win32.PostMessage(targetHwnd, WM_SYSCOMMAND, SC_MINIMIZE, IntPtr.Zero);
            else if (idx == 2)
                Win32.PostMessage(targetHwnd, WM_SYSCOMMAND, Win32.IsZoomed(targetHwnd) ? SC_RESTORE : SC_MAXIMIZE, IntPtr.Zero);
        }
    }
}
