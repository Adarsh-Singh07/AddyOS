using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace MacDock
{
    // "What's New in MacDock", as macOS shows it: icon, title and one row per headline feature. Shown once after an
    // update (OnboardingForm.ShowIfFirstRun) and re-openable from Settings > About. Two columns; scrolls on short screens.
    sealed class WhatsNewForm : Form
    {
        static WhatsNewForm open;

        // Rewrite for each release: icon (a CcGlyphs name, or one drawn in Icon below), tint, title, one or two short lines.
        static readonly string[][] Items =
        {
            new[] { "mirror", "0A84FF", "Displays", "Wireless display, and brightness for external monitors." },
            new[] { "grid", "5E5CE6", "Control Center", "Rebuilt Edit Controls and many new tiles." },
            new[] { "play", "FF375F", "Tiles that expand", "Open Media, Sound and Display into full panels." },
            new[] { "stage", "30B0C7", "Stage Manager", "Keep one window up front and recent apps at the side." },
            new[] { "rec", "FF3B30", "Capture", "Screen recording and a macOS-style screenshot pop-up." },
            new[] { "touch", "8E8E93", "Touchpad gestures", "With three-finger drag. Turn them on in Settings." },
            new[] { "airplayaudio", "0A84FF", "iPhone Share", "Send files to an iPhone by scanning a QR code." },
            new[] { "calendar", "FF9500", "Clock, calendar, weather", "World Clock, a calendar and live weather." },
            new[] { "sidebar", "34C759", "Your menu bar order", "Drag status icons into the order you like." },
            new[] { "warm", "F2B800", "Scroll to adjust", "Use the mouse wheel on volume and brightness." },
            new[] { "launch", "BF5AF2", "Launchpad", "A redesigned grid for all your apps." },
            new[] { "pill", "636366", "Island tab pill", "A compact new tab bar in the Dynamic Island." },
            new[] { "textlines", "E8A200", "Quick Note", "Keep several notes at once." },
            new[] { "reminders", "FF9F0A", "Reminders", "iOS-style reminders in the Dynamic Island." },
            new[] { "widgets", "32ADE6", "Desktop widgets", "40+ widgets, from clocks to music, that open on click." },
            new[] { "siri", "AF52DE", "Siri-style assistant", "Type or speak. Runs on your PC." },
            new[] { "mirror", "34C759", "Wallpapers", "Five original MacDock wallpapers, light and dark." },
            new[] { "moon", "5E5CE6", "StandBy screensaver", "Full-screen clocks and panels when you are away." },
            new[] { "lock", "64748B", "Dock and Launchpad", "Lock icons in place and rename apps." },
            new[] { "calendar", "30B0C7", "Your region", "Holidays, units and currency that match where you are." },
        };

        public static void Open()
        {
            if (open != null && !open.IsDisposed) { open.Activate(); return; }
            open = new WhatsNewForm(0f, Size.Empty);
            open.Show();
        }

        // Debug hook: MacDock.exe --whatsnew-shot <scale> <workAreaWidthPx> <workAreaHeightPx> <scrollPx> <out.png>
        public static int Shot(string[] a)
        {
            try
            {
                using (var f = new WhatsNewForm(float.Parse(a[0], CultureInfo.InvariantCulture), new Size(int.Parse(a[1]), int.Parse(a[2]))))
                {
                    f.CreateControl();
                    f.scroll = int.Parse(a[3]);
                    using (var bmp = new Bitmap(f.ClientSize.Width, f.ClientSize.Height))
                    {
                        using (var g = Graphics.FromImage(bmp)) f.Render(g);
                        bmp.Save(a[4], System.Drawing.Imaging.ImageFormat.Png);
                    }
                }
                return 0;
            }
            catch (Exception ex) { Program.Log(ex); return 1; }
        }

        readonly float testScale;
        Bitmap logo;
        int scroll, maxScroll;
        Rectangle button, link;
        int hot; // 0 none, 1 button, 2 link

        WhatsNewForm(float forceScale, Size forceArea)
        {
            SetUi.Apply(SetUi.WantDark());
            testScale = forceScale;
            Text = "What's New in MacDock";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            BackColor = SetUi.Content;
            DoubleBuffered = true;
            Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            if (forceScale > 0) wa = new Rectangle(Point.Empty, forceArea);
            float s = forceScale > 0 ? forceScale : Dpi.Of(wa);
            int w = Math.Min(I(820 * s), wa.Width - I(16 * s));
            int h = Math.Min(I((w >= I(700 * s) ? 880 : 900) * s), wa.Height - I(56 * s));
            ClientSize = new Size(w, h);
            Location = new Point(wa.X + (wa.Width - Width) / 2, wa.Y + Math.Max(0, (wa.Height - Height) / 2));
            try { Icon = DockForm.LogoIcon(); } catch { }
            try { logo = DockForm.Logo(); } catch { }
            KeyPreview = true;
            KeyDown += (a, e) =>
            {
                if (e.KeyCode == Keys.Escape || e.KeyCode == Keys.Enter) Close();
                else if (e.KeyCode == Keys.Down) ScrollBy(I(60 * Scale()));
                else if (e.KeyCode == Keys.Up) ScrollBy(-I(60 * Scale()));
            };
            FormClosed += (a, e) => { if (logo != null) logo.Dispose(); open = null; };
        }

        float Scale() { return testScale > 0 ? testScale : (IsHandleCreated ? Dpi.Of(Handle) : 1f); }
        static int I(float v) { return (int)Math.Round(v); }
        void ScrollBy(int d) { int n = Math.Max(0, Math.Min(maxScroll, scroll + d)); if (n != scroll) { scroll = n; Invalidate(); } }

        protected override void OnDpiChanged(DpiChangedEventArgs e) { base.OnDpiChanged(e); Invalidate(); }
        protected override void OnMouseWheel(MouseEventArgs e) { ScrollBy(-I(e.Delta / 120f * 60 * Scale())); base.OnMouseWheel(e); }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = button.Contains(e.Location) ? 1 : link.Contains(e.Location) ? 2 : 0;
            if (h != hot) { hot = h; Cursor = h == 0 ? Cursors.Default : Cursors.Hand; Invalidate(); }
            base.OnMouseMove(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && button.Contains(e.Location)) Close();
            else if (e.Button == MouseButtons.Left && link.Contains(e.Location)) SetUi.OpenTarget(Credits.YouTube);
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e) { Render(e.Graphics); }

        const TextFormatFlags Center = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        const TextFormatFlags Wrap = TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.PreserveGraphicsClipping;

        void Render(Graphics g)
        {
            g.Clear(SetUi.Content);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            float s = Scale(), pt = 72f / g.DpiY * s;
            int W = ClientSize.Width, H = ClientSize.Height;
            Font title = Typography.Text(28f * pt, Weight.Semibold), head = Typography.Text(14.5f * pt, Weight.Semibold),
                 body = Typography.Text(13f * pt), bf = Typography.Text(15f * pt, Weight.Semibold);

            int y = I(26 * s), logoSize = I(64 * s);
            if (logo != null) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(logo, (W - logoSize) / 2, y, logoSize, logoSize); }
            y += logoSize + I(10 * s);
            TextRenderer.DrawText(g, "What's New in MacDock", title, new Rectangle(0, y, W, I(40 * s)), SetUi.Text, Center);
            y += I(40 * s);
            TextRenderer.DrawText(g, "Version " + Application.ProductVersion, body, new Rectangle(0, y, W, I(22 * s)), SetUi.Dim, Center);
            int top = y + I(36 * s), bottom = H - I(104 * s);

            int cols = W >= I(700 * s) ? 2 : 1;
            int side = I(36 * s), gap = I(28 * s);
            int colW = (W - 2 * side - gap * (cols - 1)) / cols;
            int tile = I(40 * s), textX = tile + I(14 * s), textW = colW - textX;
            int rows = (Items.Length + cols - 1) / cols;
            int[] rowH = new int[rows];
            int total = 0;
            for (int i = 0; i < Items.Length; i++)
            {
                int need = I(20 * s) + TextRenderer.MeasureText(g, Items[i][3], body, new Size(textW, 0), Wrap).Height + I(18 * s);
                rowH[i / cols] = Math.Max(rowH[i / cols], Math.Max(need, tile + I(18 * s)));
            }
            foreach (int r in rowH) total += r;
            maxScroll = Math.Max(0, total - (bottom - top));
            scroll = Math.Min(scroll, maxScroll);

            GraphicsState state = g.Save();
            g.SetClip(new Rectangle(0, top, W, Math.Max(0, bottom - top)));
            int ry = top - scroll;
            for (int i = 0; i < Items.Length; i++)
            {
                string[] it = Items[i];
                int x = side + (i % cols) * (colW + gap);
                if (ry + rowH[i / cols] > top && ry < bottom)
                {
                    var box = new RectangleF(x, ry + I(2 * s), tile, tile);
                    Color tint = Color.FromArgb(unchecked((int)0xFF000000) | int.Parse(it[1], NumberStyles.HexNumber));
                    using (var gp = SetUi.Round(box, 10 * s))
                    using (var b = new SolidBrush(tint)) g.FillPath(b, gp);
                    DrawIcon(g, it[0], box.X + box.Width / 2, box.Y + box.Height / 2, s * 1.15f);
                    // TextRenderer ignores a partly clipped rectangle only with PreserveGraphicsClipping (set in Wrap).
                    TextRenderer.DrawText(g, it[2], head, new Rectangle(x + textX, ry, textW, I(20 * s)), SetUi.Text, Wrap);
                    TextRenderer.DrawText(g, it[3], body, new Rectangle(x + textX, ry + I(20 * s), textW, rowH[i / cols] - I(20 * s)), SetUi.Dim, Wrap);
                }
                if (i % cols == cols - 1) ry += rowH[i / cols];
            }
            g.Restore(state);
            if (maxScroll > 0)
            {
                float view = bottom - top, thumb = view * view / total;
                var bar = new RectangleF(W - 10 * s, top + (view - thumb) * scroll / maxScroll, 5 * s, thumb);
                using (var gp = SetUi.Round(bar, 2.5f * s))
                using (var b = new SolidBrush(SetUi.Track)) g.FillPath(b, gp);
            }

            int bw = I(260 * s), bh = I(38 * s);
            button = new Rectangle((W - bw) / 2, H - I(84 * s), bw, bh);
            using (var gp = SetUi.Round(button, 10 * s))
            using (var b = new SolidBrush(hot == 1 ? Color.FromArgb(40, 150, 255) : SetUi.Accent)) g.FillPath(b, gp);
            TextRenderer.DrawText(g, "Continue", bf, button, Color.White, Center);
            int lw = TextRenderer.MeasureText(g, Credits.Line, body).Width;
            link = new Rectangle((W - lw) / 2, H - I(34 * s), lw, I(22 * s));
            TextRenderer.DrawText(g, Credits.Line, body, link, hot == 2 ? SetUi.Accent : SetUi.Dim, Center);
        }

        // White glyph on the tinted square; the names CcGlyphs lacks are drawn here.
        static void DrawIcon(Graphics g, string name, float cx, float cy, float k)
        {
            if (name != "touch" && name != "calendar" && name != "launch" && name != "pill" && name != "reminders" && name != "widgets" && name != "siri")
            {
                CcGlyphs.Draw(g, name, cx, cy, k, Color.White);
                return;
            }
            GraphicsState state = g.Save();
            g.TranslateTransform(cx, cy);
            g.ScaleTransform(k, k);
            using (var b = new SolidBrush(Color.White))
            using (var p = new Pen(Color.White, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                if (name == "touch") // touchpad with three fingertips
                {
                    using (var gp = SetUi.Round(new RectangleF(-10, -7.5f, 20, 15), 3.5f)) g.DrawPath(p, gp);
                    for (int i = -1; i <= 1; i++) g.FillEllipse(b, i * 5.2f - 1.8f, -2.5f, 3.6f, 3.6f);
                }
                else if (name == "calendar")
                {
                    using (var gp = SetUi.Round(new RectangleF(-8.5f, -8, 17, 16.5f), 3.5f)) g.DrawPath(p, gp);
                    g.DrawLine(p, -8.5f, -3, 8.5f, -3);
                    for (int row = 0; row < 2; row++)
                        for (int i = -1; i <= 1; i++) g.FillEllipse(b, i * 4.6f - 1.2f, 0.2f + row * 3.8f, 2.4f, 2.4f);
                }
                else if (name == "launch") // 3 x 3 app grid
                {
                    for (int row = -1; row <= 1; row++)
                        for (int i = -1; i <= 1; i++)
                            using (var gp = SetUi.Round(new RectangleF(i * 6.6f - 2.5f, row * 6.6f - 2.5f, 5, 5), 1.6f)) g.FillPath(b, gp);
                }
                else if (name == "pill")
                {
                    using (var gp = SetUi.Round(new RectangleF(-11, -5.5f, 22, 11), 5.4f)) g.DrawPath(p, gp);
                    g.FillEllipse(b, -8.2f, -2.8f, 5.6f, 5.6f);
                    g.FillEllipse(b, -0.4f, -1.4f, 2.8f, 2.8f);
                    g.FillEllipse(b, 5f, -1.4f, 2.8f, 2.8f);
                }
else if (name == "widgets") // two small tiles over a wide one
                {
                    foreach (RectangleF r in new[] { new RectangleF(-9, -9, 8, 8), new RectangleF(1, -9, 8, 8), new RectangleF(-9, 1, 18, 8) })
                        using (var gp = SetUi.Round(r, 2.5f)) g.FillPath(b, gp);
                }
                else if (name == "siri") // an orb
                {
                    g.DrawEllipse(p, -9, -9, 18, 18);
                    g.FillEllipse(b, -4, -4, 8, 8);
                }
                else // reminders: a bulleted list
                {
                    for (int row = -1; row <= 1; row++)
                    {
                        g.FillEllipse(b, -9, row * 6f - 1.8f, 3.6f, 3.6f);
                        g.DrawLine(p, -2, row * 6f, 8.5f, row * 6f);
                    }
                }
            }
            g.Restore(state);
        }
    }
}
