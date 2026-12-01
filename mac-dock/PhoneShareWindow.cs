using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace MacDock
{
    // The File Share card: QR code, progress, "Add files" (or drop files on it). Closing it stops the web page.
    sealed class PhoneShareWindow : Form
    {
        static PhoneShareWindow current;
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);

        static readonly Color Back = Color.FromArgb(40, 41, 48), Line = Color.FromArgb(62, 64, 74), Txt = Color.FromArgb(245, 246, 250), Sub = Color.FromArgb(150, 154, 168),
            Accent = Color.FromArgb(10, 132, 255), Pill = Color.FromArgb(66, 68, 80);

        PhoneShareServer server;
        bool[,] code;
        readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer { Interval = 500 };
        readonly float s;
        string problem = "", shown = "";
        Rectangle leftRect, midRect, rightRect;
        int hover;
        Point grab;

        public static void Open(string[] paths)
        {
            paths = (paths ?? new string[0]).Where(x => File.Exists(x) || Directory.Exists(x)).ToArray();
            if (current == null || current.IsDisposed) { current = new PhoneShareWindow(); current.Show(); }
            current.Add(paths);
            current.Activate();
            SetForegroundWindow(current.Handle);
        }

        string[] waiting = new string[0]; // files chosen while the feature is still off

        PhoneShareWindow()
        {
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; KeyPreview = true; DoubleBuffered = true;
            BackColor = Back; AllowDrop = true; StartPosition = FormStartPosition.Manual;
            s = DeviceDpi / 96f;
            Size = new Size(V(400), V(510));
            Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);
            int top = Height - V(54), h = V(36);
            leftRect = new Rectangle(V(20), top, V(110), h);
            midRect = new Rectangle(V(138), top, V(138), h);
            rightRect = new Rectangle(Width - V(116), top, V(96), h);
            KeyDown += (a, e) => { if (e.KeyCode == Keys.Escape) Close(); };
            tick.Tick += (a, e) => Poll();
            FormClosed += (a, e) => { tick.Stop(); Stop(); if (current == this) current = null; };
            if (PhoneShareServer.Enabled) Begin();
        }

        int V(int px) { return (int)Math.Round(px * s); }

        void Begin()
        {
            var one = new PhoneShareServer();
            one.Add(waiting);
            if (!one.Start()) { problem = one.Status; one.Dispose(); Invalidate(); return; }
            server = one; problem = ""; code = Qr.Make(one.Url);
            tick.Start(); Invalidate();
        }

        void Stop() { if (server != null) { server.Dispose(); server = null; } }

        void Add(string[] paths)
        {
            if (server != null) server.Add(paths);
            else waiting = waiting.Union(paths).ToArray();
            Invalidate();
        }

        void Poll()
        {
            if (server == null) return;
            if (!PhoneShareServer.Enabled || (!server.Busy && (DateTime.UtcNow - server.LastUse).TotalMinutes > 5)) { Close(); return; }
            string now = server.Status + "|" + server.Summary;
            if (now != shown) { shown = now; Invalidate(); }
        }

        void Pick()
        {
            var t = new Thread(() =>
            {
                string[] picked;
                using (var owner = new Form { TopMost = true, ShowInTaskbar = false, Opacity = 0, StartPosition = FormStartPosition.Manual, Location = new Point(-2000, -2000), Size = new Size(1, 1) })
                using (var dlg = new OpenFileDialog { Multiselect = true, Title = "Send files", CheckFileExists = true })
                {
                    owner.Show();
                    if (dlg.ShowDialog(owner) != DialogResult.OK) return;
                    picked = dlg.FileNames;
                }
                if (!IsDisposed) BeginInvoke(new Action(() => Add(picked)));
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int round = 2; DwmSetWindowAttribute(Handle, 33, ref round, 4); // rounded corners on Windows 11
        }

        protected override void OnDragEnter(DragEventArgs e) { e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; }
        protected override void OnDragDrop(DragEventArgs e) { var got = e.Data.GetData(DataFormats.FileDrop) as string[]; if (got != null) Add(got); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Back);
            using (var p = new Pen(Line)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            using (Font f = Typography.Copy(13.5f, Weight.Semibold)) Label(g, "File Share", f, 18, 28, Txt);
            using (Font f = Typography.Copy(10f))
            {
                if (server == null)
                {
                    bool off = !PhoneShareServer.Enabled;
                    Label(g, off ? "File Share is off" : problem, f, 200, 22, Txt);
                    Label(g, "Opens a page on your Wi-Fi only while", f, 232, 20, Sub);
                    Label(g, "this window is open.", f, 252, 20, Sub);
                    DrawButton(g, midRect, off ? "Turn On" : "Try Again", 2, true);
                }
                else
                {
                    Label(g, "Scan with a phone camera (same Wi-Fi)", f, 48, 20, Sub);
                    DrawCode(g, new Rectangle(V(70), V(80), V(260), V(260)));
                    Label(g, "or open " + server.Address + "   code " + server.Code, f, 348, 20, Sub);
                    Label(g, Typography.Safe(server.Summary), f, 378, 20, Txt);
                    Label(g, Typography.Safe(server.Status), f, 402, 20, Sub);
                    int done = server.Progress;
                    if (done >= 0)
                    {
                        var bar = new Rectangle(V(40), V(430), Width - V(80), V(6));
                        using (var br = new SolidBrush(Pill)) g.FillRectangle(br, bar);
                        bar.Width = bar.Width * done / 100;
                        using (var br = new SolidBrush(Accent)) g.FillRectangle(br, bar);
                    }
                    DrawButton(g, leftRect, "Add Files", 1, false);
                    DrawButton(g, midRect, "Open Received", 2, false);
                }
            }
            DrawButton(g, rightRect, server != null ? "Stop" : "Close", 3, false);
        }

        void Label(Graphics g, string text, Font f, int y, int height, Color c)
        {
            TextRenderer.DrawText(g, text, f, new Rectangle(V(20), V(y), Width - V(40), V(height)), c, Back,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }

        // Whole pixels per module on a white card, so the camera reads it cleanly.
        void DrawCode(Graphics g, Rectangle r)
        {
            if (code == null) return;
            int n = code.GetLength(0), m = r.Width / (n + 8), side = m * n, x0 = r.Left + (r.Width - side) / 2, y0 = r.Top + (r.Height - side) / 2;
            g.FillRectangle(Brushes.White, r);
            g.SmoothingMode = SmoothingMode.None;
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) if (code[x, y]) g.FillRectangle(Brushes.Black, x0 + x * m, y0 + y * m, m, m);
            g.SmoothingMode = SmoothingMode.AntiAlias;
        }

        void DrawButton(Graphics g, Rectangle r, string text, int id, bool primary)
        {
            Color back = primary ? Accent : hover == id ? Color.FromArgb(84, 87, 100) : Pill;
            int d = r.Height;
            using (var path = new GraphicsPath())
            {
                path.AddArc(r.Left, r.Top, d, d, 90, 180); path.AddArc(r.Right - d, r.Top, d, d, 270, 180); path.CloseFigure();
                using (var br = new SolidBrush(back)) g.FillPath(br, path);
            }
            using (Font f = Typography.Copy(10f, Weight.Semibold))
                TextRenderer.DrawText(g, text, f, r, Txt, back, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        int Hit(Point p) { return rightRect.Contains(p) ? 3 : midRect.Contains(p) ? 2 : server != null && leftRect.Contains(p) ? 1 : 0; }

        protected override void OnMouseDown(MouseEventArgs e) { grab = e.Location; base.OnMouseDown(e); }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && Hit(grab) == 0) Location = new Point(Left + e.X - grab.X, Top + e.Y - grab.Y);
            int h = Hit(e.Location);
            if (h != hover) { hover = h; Cursor = h > 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            int h = Hit(e.Location);
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left || h != Hit(grab)) return;
            if (h == 3) Close();
            else if (h == 1) Pick();
            else if (h == 2 && server == null) { PhoneShareServer.Enabled = true; Begin(); }
            else if (h == 2)
            {
                try { Directory.CreateDirectory(server.SaveDir); Process.Start("explorer.exe", "\"" + server.SaveDir + "\""); }
                catch (Exception ex) { Program.Log(ex); }
            }
        }
    }
}
