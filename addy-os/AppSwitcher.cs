using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace AddyOS
{
    sealed class AppSwitcher : Form
    {
        sealed class Entry
        {
            public IntPtr Hwnd;
            public string Title;
            public string AppName;
            public Bitmap Icon;
        }

        const int GWL_EXSTYLE = -20;
        const int WS_EX_TOOLWINDOW = 0x00000080;
        const int WS_EX_NOACTIVATE = 0x08000000;
        const int WS_EX_LAYERED = 0x00080000;
        const int WS_EX_TOPMOST = 0x00000008;
        const uint WM_SYSCOMMAND = 0x0112;
        static readonly IntPtr SC_MINIMIZE = new IntPtr(0xF020);
        static readonly IntPtr SC_CLOSE = new IntPtr(0xF060);

        delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int idx);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
        [DllImport("user32.dll")] static extern int GetWindowTextLength(IntPtr h);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int val, int size);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
        [DllImport("user32.dll")] static extern IntPtr GetClassLongPtr(IntPtr h, int nIndex);
        [DllImport("user32.dll", EntryPoint = "GetClassLong")] static extern IntPtr GetClassLong32(IntPtr h, int nIndex);

        static readonly Dictionary<string, Bitmap> iconCache = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
        static readonly uint selfPid = (uint)Process.GetCurrentProcess().Id;
        static AppSwitcher instance;

        public static bool Enabled { get { return SetCfg.GetBool("alt-tab-switcher", true); } }
        public static bool IsOpen { get { return instance != null && !instance.IsDisposed && instance.Visible; } }

        readonly List<Entry> entries = new List<Entry>();
        Surface surface;
        int selectedIndex;
        int hoverIndex = -1;
        Font titleFont, hintFont;

        AppSwitcher()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            titleFont = Typography.Text(11f, Weight.Semibold);
            hintFont = Typography.Text(8.5f, Weight.Regular);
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

        static void Ensure()
        {
            if (instance == null || instance.IsDisposed) instance = new AppSwitcher();
        }

        public static void Begin(bool reverse)
        {
            DockForm dock = DockForm.Instance;
            if (dock == null || dock.IsDisposed || !dock.IsHandleCreated) return;
            dock.BeginInvoke((Action)(() =>
            {
                Ensure();
                instance.OpenNow(reverse);
            }));
        }

        public static void Step(bool reverse)
        {
            DockForm dock = DockForm.Instance;
            if (dock == null || dock.IsDisposed || !dock.IsHandleCreated) return;
            dock.BeginInvoke((Action)(() =>
            {
                if (!IsOpen) return;
                instance.MoveSelection(reverse ? -1 : 1);
            }));
        }

        public static void Commit()
        {
            DockForm dock = DockForm.Instance;
            if (dock == null || dock.IsDisposed || !dock.IsHandleCreated) return;
            dock.BeginInvoke((Action)(() =>
            {
                if (!IsOpen) return;
                instance.ActivateSelected();
            }));
        }

        public static void Cancel()
        {
            DockForm dock = DockForm.Instance;
            if (dock == null || dock.IsDisposed || !dock.IsHandleCreated) return;
            dock.BeginInvoke((Action)(() =>
            {
                if (!IsOpen) return;
                instance.HideSwitcher();
            }));
        }

        public static void ActionKey(int vk)
        {
            DockForm dock = DockForm.Instance;
            if (dock == null || dock.IsDisposed || !dock.IsHandleCreated) return;
            dock.BeginInvoke((Action)(() =>
            {
                if (!IsOpen) return;
                if (vk == (int)Keys.Q) instance.QuitSelected();
                else if (vk == (int)Keys.H) instance.HideSelected();
                else if (vk == (int)Keys.Left || vk == (int)Keys.Up) instance.MoveSelection(-1);
                else if (vk == (int)Keys.Right || vk == (int)Keys.Down) instance.MoveSelection(1);
                else if (vk == (int)Keys.Enter) instance.ActivateSelected();
            }));
        }

        void OpenNow(bool reverse)
        {
            CollectWindows();
            if (entries.Count == 0) { HideSwitcher(); return; }
            selectedIndex = entries.Count > 1 ? (reverse ? entries.Count - 1 : 1) : 0;
            hoverIndex = -1;
            LayoutAndShow();
        }

        void MoveSelection(int delta)
        {
            if (entries.Count == 0) return;
            selectedIndex = (selectedIndex + delta + entries.Count) % entries.Count;
            Redraw();
        }

        void ActivateSelected()
        {
            if (entries.Count == 0 || selectedIndex < 0 || selectedIndex >= entries.Count) { HideSwitcher(); return; }
            IntPtr hwnd = entries[selectedIndex].Hwnd;
            HideSwitcher();
            if (IsWindow(hwnd)) WinUtil.Focus(hwnd);
        }

        void QuitSelected()
        {
            if (entries.Count == 0 || selectedIndex < 0 || selectedIndex >= entries.Count) return;
            IntPtr hwnd = entries[selectedIndex].Hwnd;
            if (IsWindow(hwnd)) Win32.PostMessage(hwnd, WM_SYSCOMMAND, SC_CLOSE, IntPtr.Zero);
            entries.RemoveAt(selectedIndex);
            if (entries.Count == 0) { HideSwitcher(); return; }
            if (selectedIndex >= entries.Count) selectedIndex = entries.Count - 1;
            LayoutAndShow();
        }

        void HideSelected()
        {
            if (entries.Count == 0 || selectedIndex < 0 || selectedIndex >= entries.Count) return;
            IntPtr hwnd = entries[selectedIndex].Hwnd;
            if (IsWindow(hwnd) && !IsIconic(hwnd))
                Win32.PostMessage(hwnd, WM_SYSCOMMAND, SC_MINIMIZE, IntPtr.Zero);
            MoveSelection(1);
        }

        void HideSwitcher()
        {
            try { LiveBlur.Set(this); } catch { }
            if (Visible) Hide();
        }

        void CollectWindows()
        {
            entries.Clear();
            EnumWindows((hwnd, lp) =>
            {
                if (hwnd == Handle || !IsWindowVisible(hwnd)) return true;
                int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
                if ((ex & WS_EX_TOOLWINDOW) != 0) return true;
                int cloaked = 0;
                if (DwmGetWindowAttribute(hwnd, 14, out cloaked, 4) == 0 && cloaked != 0) return true;
                if (GetWindowTextLength(hwnd) == 0) return true;

                uint pid;
                GetWindowThreadProcessId(hwnd, out pid);
                if (pid == selfPid && hwnd != SettingsForm.Window && !MacWindow.IsOne(hwnd)) return true;

                var cls = new StringBuilder(64);
                GetClassName(hwnd, cls, cls.Capacity);
                string c = cls.ToString();
                if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd" || c == "Windows.UI.Core.CoreWindow") return true;

                var sb = new StringBuilder(256);
                Win32.GetWindowText(hwnd, sb, sb.Capacity);
                string title = Typography.Safe(sb.ToString().Trim());
                if (title.Length == 0) return true;

                string exe = DockForm.ProcessPath(pid);
                string appName = !string.IsNullOrEmpty(exe) ? AppInfo.Description(exe) : null;
                if (string.IsNullOrWhiteSpace(appName))
                    appName = !string.IsNullOrEmpty(exe) ? Path.GetFileNameWithoutExtension(exe) : title;
                if (string.Equals(appName, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase))
                    appName = title;

                entries.Add(new Entry
                {
                    Hwnd = hwnd,
                    Title = title,
                    AppName = Typography.Safe(appName.Trim()),
                    Icon = IconForWindow(hwnd, exe)
                });
                return entries.Count < 14;
            }, IntPtr.Zero);
        }

        static Bitmap IconForWindow(IntPtr hwnd, string exe)
        {
            if (!string.IsNullOrEmpty(exe))
            {
                Bitmap cached;
                lock (iconCache)
                {
                    if (iconCache.TryGetValue(exe, out cached)) return cached;
                }
            }

            Bitmap bmp = null;
            try
            {
                if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
                    bmp = DockForm.LoadShellIcon(exe, 0, 0);
            }
            catch { }

            if (bmp == null)
            {
                try
                {
                    IntPtr hIcon = IntPtr.Zero;
                    IntPtr res;
                    if (SendMessageTimeout(hwnd, 0x007F, new IntPtr(2), IntPtr.Zero, 2, 40, out res) != IntPtr.Zero && res != IntPtr.Zero)
                        hIcon = res;
                    else
                        hIcon = IntPtr.Size == 8 ? GetClassLongPtr(hwnd, -14) : GetClassLong32(hwnd, -14);
                    if (hIcon != IntPtr.Zero)
                    {
                        using (Icon ic = Icon.FromHandle(hIcon))
                            bmp = new Bitmap(ic.ToBitmap(), 96, 96);
                    }
                }
                catch { }
            }

            if (bmp != null)
            {
                Bitmap squircle = IconFetcher.BuildFrostedSquircle(bmp, 256);
                if (squircle != null) { bmp.Dispose(); bmp = squircle; }
                if (!string.IsNullOrEmpty(exe))
                {
                    lock (iconCache) { iconCache[exe] = bmp; }
                }
            }
            return bmp;
        }

        const int TileW = 92, TileH = 92, TileGap = 10, PadX = 24, PadTop = 20, FooterH = 48;

        void LayoutAndShow()
        {
            int count = Math.Max(1, entries.Count);
            Rectangle scr = Screen.FromPoint(Cursor.Position).Bounds;
            int maxW = Math.Max(420, scr.Width - 120);
            int fit = Math.Min(count, Math.Max(1, (maxW - PadX * 2 + TileGap) / (TileW + TileGap)));
            int w = Math.Max(320, PadX * 2 + fit * TileW + (fit - 1) * TileGap);
            int h = PadTop + TileH + FooterH;

            int x = scr.Left + (scr.Width - w) / 2;
            int y = scr.Top + (scr.Height - h) / 2;

            if (surface == null || surface.Width != w || surface.Height != h)
            {
                if (surface != null) surface.Dispose();
                surface = new Surface(w, h);
            }
            SetBounds(x, y, w, h);
            if (!Visible) Show();
            SetWindowPos(Handle, new IntPtr(-1), x, y, w, h, 0x0010 | 0x0040);
            Redraw();
        }

        RectangleF TileRect(int index)
        {
            return new RectangleF(PadX + index * (TileW + TileGap), PadTop, TileW, TileH);
        }

        void Redraw()
        {
            if (surface == null || !IsHandleCreated || IsDisposed) return;
            using (Graphics g = surface.Begin())
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                Typography.Prepare(g);

                var shell = new RectangleF(1f, 1f, Width - 2f, Height - 2f);
                const float rad = 28f;
                using (var path = IslandForm.Continuous(shell, rad))
                using (var bg = new LinearGradientBrush(shell, Color.FromArgb(206, 20, 24, 34), Color.FromArgb(224, 14, 17, 24), LinearGradientMode.Vertical))
                using (var rim = new Pen(Color.FromArgb(72, 255, 255, 255), 1f))
                {
                    g.FillPath(bg, path);
                    if (!GlassRim.Around(g, shell, rad, 0.7f))
                        g.DrawPath(rim, path);
                }

                int maxShow = Math.Max(1, (Width - PadX * 2 + TileGap) / (TileW + TileGap));
                int start = 0;
                if (selectedIndex >= maxShow) start = selectedIndex - maxShow + 1;
                int visibleCount = Math.Min(maxShow, entries.Count - start);

                for (int i = 0; i < visibleCount; i++)
                {
                    int idx = start + i;
                    RectangleF tr = TileRect(i);
                    bool sel = idx == selectedIndex;
                    bool hot = idx == hoverIndex;
                    if (sel || hot)
                    {
                        using (var tp = IslandForm.Continuous(tr, 20f))
                        using (var tb = new SolidBrush(Color.FromArgb(sel ? 58 : 26, 255, 255, 255)))
                        using (var border = new Pen(Color.FromArgb(sel ? 140 : 48, sel ? Color.FromArgb(100, 175, 255) : Color.White), sel ? 1.5f : 1f))
                        {
                            g.FillPath(tb, tp);
                            g.DrawPath(border, tp);
                        }
                    }

                    Entry ent = entries[idx];
                    float iconSz = 62f;
                    var ir = new RectangleF(tr.Left + (tr.Width - iconSz) / 2f, tr.Top + (tr.Height - iconSz) / 2f, iconSz, iconSz);
                    if (ent.Icon != null)
                        g.DrawImage(ent.Icon, ir);
                    else
                    {
                        using (var fb = new SolidBrush(Color.FromArgb(160, 70, 90, 125)))
                        using (var fp = Layered.RoundedRect(ir, 14f))
                            g.FillPath(fb, fp);
                    }
                }

                if (selectedIndex >= 0 && selectedIndex < entries.Count)
                {
                    Entry cur = entries[selectedIndex];
                    string label = string.IsNullOrEmpty(cur.AppName) ? cur.Title : cur.AppName;
                    using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                    using (var wb = new SolidBrush(Color.FromArgb(248, 255, 255, 255)))
                    using (var gb = new SolidBrush(Color.FromArgb(148, 255, 255, 255)))
                    {
                        g.DrawStringAA(label, titleFont, wb, new RectangleF(16, PadTop + TileH + 4, Width - 32, 20), fmt);
                        g.DrawStringAA("Tab / Arrows: Switch   \u2022   Q: Close   \u2022   H: Minimize   \u2022   Esc: Cancel", hintFont, gb, new RectangleF(16, Height - 22, Width - 32, 16), fmt);
                    }
                }
            }
            LiveBlur.Set(this, new GlassShape(new RectangleF(1f, 1f, Width - 2f, Height - 2f), 28f));
            surface.Present(Handle, Left, Top);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int maxShow = Math.Max(1, (Width - PadX * 2 + TileGap) / (TileW + TileGap));
            int start = selectedIndex >= maxShow ? selectedIndex - maxShow + 1 : 0;
            int found = -1;
            for (int i = 0; i < Math.Min(maxShow, entries.Count - start); i++)
                if (TileRect(i).Contains(e.Location)) { found = start + i; break; }
            if (found != hoverIndex) { hoverIndex = found; Redraw(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && hoverIndex >= 0 && hoverIndex < entries.Count)
            {
                selectedIndex = hoverIndex;
                ActivateSelected();
            }
        }
    }
}
