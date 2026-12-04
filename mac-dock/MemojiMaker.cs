// "Create Memoji" sheet: a bundled memoji on one of 18 background colours, optionally flipped, composed as
// Tapback-Memojis (MIT) does it. Saved as "@avatar k<n>c<colour>[f]". "Create Emoji" is the same sheet over the
// bundled colour emoji, saved as "@avatar u<code points>_<colour>[f]"; clicking the chosen one again changes skin tone.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace MacDock
{
    sealed class MemojiMaker : Form
    {
        const int W = 480, H = 600, Edge = 24, Preview = 176, Cell = 52, Step_ = 62, Cols = 7, Swatch = 30, SwatchStep = 48;
        const int TabTop = 238, TabStep = 54;
        static readonly string[] Tabs = { "😀", "🐶", "🍎", "⚽", "🚗", "💡", "🔣", "🏁" }; // EmojiItem.Group 1..8
        readonly Rectangle Chooser;
        readonly bool emojiMode;
        readonly List<EmojiItem> emoji = new List<EmojiItem>();
        readonly int[] tabRow = new int[Tabs.Length];
        string chosen = "😀";
        const int SwatchTop = 450, FlipTop = 520, ButtonTop = 558;

        int memoji = 1, color, hover = -1, hoverSwatch = -1;
        bool flip;
        float offset, pop = 1f;
        Bitmap preview;
        readonly SmoothScroll scroll;
        readonly SetToggle flipSwitch = new SetToggle();
        readonly FrameTimer anim;
        readonly FrameClock clock = new FrameClock();
        readonly Random random = new Random();

        public string Id { get { return emojiMode ? Avatars.EmojiId(chosen, color, flip) : "k" + memoji + "c" + color + (flip ? "f" : ""); } }
        int Count { get { return emojiMode ? emoji.Count : Avatars.MemojiIds().Length; } }

        // Done saves and selects the picture; Cancel changes nothing.
        public static void Choose(IWin32Window owner, bool emojiPictures = false)
        {
            AvatarCrop.IsOpen = true; // Settings leaves the wheel and keys to this sheet
            try
            {
                using (var f = new MemojiMaker(Avatars.Current(), emojiPictures))
                    if (f.ShowDialog(owner) == DialogResult.OK) Avatars.Select(f.Id);
            }
            finally { AvatarCrop.IsOpen = false; }
        }

        MemojiMaker(string current, bool emojiPictures)
        {
            int n, c; bool f;
            string text;
            emojiMode = emojiPictures;
            Chooser = emojiMode ? new Rectangle(Edge, TabTop + 34, W - 2 * Edge, 162) : new Rectangle(Edge, TabTop, W - 2 * Edge, 196);
            if (emojiMode)
            {
                // one group after another, each starting on its own row, so a tab can jump to it
                for (int g = 1; g <= Tabs.Length; g++)
                {
                    while (emoji.Count % Cols != 0) emoji.Add(null);
                    tabRow[g - 1] = emoji.Count / Cols;
                    emoji.AddRange(EmojiFont.Items.Where(i => i.Group == g && EmojiFont.Has(i.Text)));
                }
                if (Avatars.ParseEmoji(current, out text, out c, out f)) { chosen = text; color = c; flip = f; }
                else color = 7;
                memoji = emoji.FindIndex(i => i != null && (i.Text == chosen || (i.Tones != null && i.Tones.Any(t => t.Text == chosen)))) + 1;
            }
            else if (Avatars.ParseMemoji(current, out n, out c, out f)) { memoji = n; color = Math.Max(0, c); flip = f; }
            Text = emojiMode ? "Create Emoji" : "Create Memoji";
            MacLook.Sheet(this, true);
            MaximizeBox = MinimizeBox = ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            TopMost = true;
            DoubleBuffered = true;
            BackColor = SetUi.Content;
            ClientSize = new Size(W, H);
            scroll = new SmoothScroll(this, () => offset, v => offset = v, () => MaxScroll, () => Chooser.Height, () => Invalidate(Chooser));
            ShowChosen();

            flipSwitch.SetBounds(W - Edge - 40, FlipTop, 40, 24);
            flipSwitch.On = flip;
            flipSwitch.Changed += (s, e) => { flip = flipSwitch.On; Refresh_(); };
            Controls.Add(flipSwitch);
            var shuffle = Pill("Random", Edge, false);
            shuffle.Click += (s, e) =>
            {
                do memoji = random.Next(1, Count + 1); while (emojiMode && emoji[memoji - 1] == null);
                if (emojiMode) chosen = emoji[memoji - 1].Text;
                color = random.Next(Avatars.MemojiColors.Length);
                ShowChosen();
                Refresh_();
            };
            var done = Pill("Done", W - Edge - 100, true);
            done.DialogResult = DialogResult.OK;
            var cancel = Pill("Cancel", W - Edge - 210, false);
            cancel.DialogResult = DialogResult.Cancel;
            AcceptButton = done; CancelButton = cancel;

            anim = new FrameTimer(this); // one step per monitor refresh
            anim.Tick += (s, e) =>
            {
                pop += (1f - pop) * (float)(1 - Math.Exp(-18 * clock.Next()));
                if (1f - pop < 0.002f) { pop = 1f; anim.Stop(); }
                Invalidate(PreviewArea);
                Update();
            };
            Refresh_();
        }

        Button Pill(string text, int x, bool primary)
        {
            var b = new Button { Text = text, Font = Typography.Body(), BackColor = SetUi.Content, UseVisualStyleBackColor = false };
            b.SetBounds(x, ButtonTop, 100, 32);
            MacLook.Pill(b, primary);
            Controls.Add(b);
            return b;
        }

        static Rectangle PreviewArea { get { return new Rectangle((W - Preview) / 2 - 4, 48, Preview + 8, Preview + 8); } }
        float MaxScroll { get { return Math.Max(0, (Count + Cols - 1) / Cols * Step_ - Chooser.Height); } }
        void ShowChosen() { offset = Math.Max(0, Math.Min(MaxScroll, (memoji - 1) / Cols * Step_ - Step_)); }
        static Rectangle TabRect(int i) { return new Rectangle(Edge + i * TabStep + 11, TabTop, 28, 28); }

        // Re-renders the preview (at least 512 px) and gives it a small spring.
        void Refresh_()
        {
            var old = preview;
            preview = Avatars.Render(Id, Math.Max(512, Preview * 2));
            if (old != null) { old.Dispose(); if (!Motion.Reduced) { pop = 0.92f; clock.Reset(); anim.Start(); } }
            Invalidate();
        }

        Rectangle CellRect(int i)
        {
            return new Rectangle(Chooser.X + 6 + (i % Cols) * Step_, Chooser.Y + 5 + (i / Cols) * Step_ - (int)Math.Round(offset), Cell, Cell);
        }

        static Rectangle SwatchRect(int i)
        {
            return new Rectangle(Edge + 9 + (i % 9) * SwatchStep, SwatchTop - 8 + (i / 9) * (Swatch + 8), Swatch, Swatch);
        }

        int CellAt(Point p)
        {
            if (!Chooser.Contains(p)) return -1;
            for (int i = 0; i < Count; i++) if (CellRect(i).Contains(p) && (!emojiMode || emoji[i] != null)) return i;
            return -1;
        }

        static int SwatchAt(Point p)
        {
            for (int i = 0; i < Avatars.MemojiColors.Length; i++) if (SwatchRect(i).Contains(p)) return i;
            return -1;
        }

        static void DrawEmoji(Graphics g, string text, Rectangle r)
        {
            Bitmap b = EmojiFont.Image(text, r.Width);
            if (b != null) lock (b) g.DrawImage(b, r);
        }

        int TabAt(Point p)
        {
            for (int i = 0; emojiMode && i < Tabs.Length; i++) if (TabRect(i).Contains(p)) return i;
            return -1;
        }

        void Repaint()
        {
            try { if (IsHandleCreated) BeginInvoke((MethodInvoker)(() => Invalidate(Chooser))); } catch (InvalidOperationException) { } // sheet closed meanwhile
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var centre = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
            SetText.DrawText(g, Text, Typography.Title(), new Rectangle(0, 12, W, 28), SetUi.Text, centre);
            float d = Preview * pop;
            g.DrawImage(preview, new RectangleF((W - d) / 2, 52 + (Preview - d) / 2, d, d));

            var state = g.Save();
            g.SetClip(Chooser, CombineMode.Intersect);
            string[] ids = emojiMode ? null : Avatars.MemojiIds();
            for (int i = 0; i < Count; i++)
            {
                Rectangle r = CellRect(i);
                if (!Chooser.IntersectsWith(Rectangle.Inflate(r, 5, 5))) continue;
                if (!emojiMode) Avatars.DrawLazy(g, r, ids[i], Repaint);
                else if (emoji[i] == null) continue;
                else DrawEmoji(g, i == memoji - 1 ? chosen : emoji[i].Text, Rectangle.Inflate(r, -7, -7));
                g.SmoothingMode = SmoothingMode.AntiAlias;
                if (i == memoji - 1) using (var p = new Pen(SetUi.Accent, 2.5f)) g.DrawEllipse(p, r.X - 3.5f, r.Y - 3.5f, r.Width + 7, r.Height + 7);
                else if (i == hover) using (var p = new Pen(SetUi.Dim, 1.5f)) g.DrawEllipse(p, r.X - 3, r.Y - 3, r.Width + 6, r.Height + 6);
            }
            g.Restore(state);
            if (emojiMode)
                for (int i = 0; i < Tabs.Length; i++) DrawEmoji(g, Tabs[i], Rectangle.Inflate(TabRect(i), -3, -3));

            for (int i = 0; i < Avatars.MemojiColors.Length; i++)
            {
                Rectangle r = SwatchRect(i);
                if (i == hoverSwatch && i != color) r.Inflate(2, 2);
                using (var b = new SolidBrush(Avatars.MemojiColors[i])) g.FillEllipse(b, r);
                if (i == color) using (var p = new Pen(SetUi.Accent, 2.5f)) g.DrawEllipse(p, r.X - 4, r.Y - 4, r.Width + 8, r.Height + 8);
            }
            SetText.DrawText(g, "Flip", Typography.Body(), new Rectangle(Edge, FlipTop, 120, 24), SetUi.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int c = CellAt(e.Location), s = SwatchAt(e.Location);
            Cursor = c >= 0 || s >= 0 || TabAt(e.Location) >= 0 ? Cursors.Hand : Cursors.Default;
            if (c != hover || s != hoverSwatch) { hover = c; hoverSwatch = s; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int c = CellAt(e.Location), s = SwatchAt(e.Location);
            int tab = TabAt(e.Location);
            if (tab >= 0) { offset = Math.Min(MaxScroll, tabRow[tab] * Step_); Invalidate(Chooser); }
            else if (c >= 0)
            {
                if (emojiMode)
                {
                    List<EmojiItem> tones = emoji[c].Tones;
                    if (c != memoji - 1 || tones == null) chosen = emoji[c].Text;
                    else chosen = tones[(tones.FindIndex(t => t.Text == chosen) + 1) % tones.Count].Text;
                }
                memoji = c + 1; Refresh_(); Invalidate(Chooser);
            }
            else if (s >= 0) { color = s; Refresh_(); }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            scroll.Wheel(e.Delta, 0.6f);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { if (anim != null) anim.Dispose(); if (preview != null) preview.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
