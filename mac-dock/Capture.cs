// One-click screenshot for the menu bar and Control Center, and the small pop-up label. Recording is Rec.cs.

using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace MacDock
{
    static partial class ScreenCapture
    {
        // Four independent toggles. Each defaults to the legacy shared @capture-buttons value so existing users see no change.
        static bool Flag(string key) { return SetCfg.GetBool(key, SetCfg.GetBool("capture-buttons", true)); }
        public static bool BarShot { get { return Flag("capture-bar-shot"); } set { SetCfg.SetBool("capture-bar-shot", value); } }
        public static bool BarRec { get { return Flag("capture-bar-rec"); } set { SetCfg.SetBool("capture-bar-rec", value); } }
        public static bool TileShot { get { return Flag("capture-tile-shot"); } set { SetCfg.SetBool("capture-tile-shot", value); } }
        public static bool TileRec { get { return Flag("capture-tile-rec"); } set { SetCfg.SetBool("capture-tile-rec", value); } }

        // Menu bar and Control Center button: whole desktop (see ScreenCapture.cs).
        public static void Screenshot()
        {
            var t = new System.Windows.Forms.Timer { Interval = 350 }; // let the clicked panel leave the screen first
            t.Tick += (s, e) => { t.Dispose(); Take(ShotKind.Full, 0, true); };
            t.Start();
        }

        // Small self-closing label at the top centre of the screen.
        internal static void Toast(string text)
        {
            var t = new Thread(() =>
            {
                try
                {
                    Screen screen = Screen.PrimaryScreen;
                    float sc = Dpi.Of(screen), system;
                    using (Graphics dg = Graphics.FromHwnd(IntPtr.Zero)) system = dg.DpiX / 96f;
                    var f = new Form
                    {
                        FormBorderStyle = FormBorderStyle.None, AutoScaleMode = AutoScaleMode.None, ShowInTaskbar = false, TopMost = true, StartPosition = FormStartPosition.Manual,
                        BackColor = Color.FromArgb(32, 32, 36), Opacity = 0.96, Size = new Size((int)(260 * sc), (int)(34 * sc))
                    };
                    var l = new ToastLabel { Text = text, Font = Typography.Text(10f * sc / system), Dock = DockStyle.Fill };
                    using (var mg = f.CreateGraphics()) { int w = (int)Math.Ceiling(mg.MeasureString(text, l.Font, 4000).Width) + (int)(40 * sc); f.Width = Math.Max((int)(200 * sc), Math.Min(w, (int)(520 * sc))); }
                    f.Region = new Region(SetUi.Round(new RectangleF(0, 0, f.Width, f.Height), 10 * sc));
                    f.Controls.Add(l);
                    Rectangle wa = screen.WorkingArea;
                    f.Location = new Point(wa.Left + (wa.Width - f.Width) / 2, wa.Top + (int)(36 * sc));
                    var tm = new System.Windows.Forms.Timer { Interval = 1800 };
                    tm.Tick += (s, e) => { tm.Stop(); f.Close(); };
                    f.Shown += (s, e) => tm.Start();
                    Application.Run(f);
                }
                catch { }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
        }
    }

    // Toast text: grayscale anti-aliasing, centred, ellipsis instead of clipping.
    sealed class ToastLabel : Control
    {
        public ToastLabel() { SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true); BackColor = Color.FromArgb(32, 32, 36); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using (var sf = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            using (var b = new SolidBrush(Color.FromArgb(245, 245, 247)))
                g.DrawString(Text, Font, b, new RectangleF(16, 0, Width - 32, Height), sf);
        }
    }
}
