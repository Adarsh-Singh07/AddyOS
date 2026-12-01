// Widget tests without touching the person's desktop: "MacDock.exe --test-profile <folder>" runs only the desktop
// widgets, over a backdrop that covers the main screen, with every setting, widget file and log line inside that folder.
// No dock, bar or island; no taskbar, start-up or wallpaper changes. A click on the backdrop, or "quit" in
// scratch\widgets.trigger, ends it.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace MacDock
{
    static class WidgetTest
    {
        sealed class Backdrop : Form
        {
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x80 | 0x08000000; return cp; } } // no taskbar button, never takes the keyboard

            public Backdrop()
            {
                FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
                AutoScaleMode = AutoScaleMode.None; TopMost = true; DoubleBuffered = true; Bounds = Screen.PrimaryScreen.Bounds; Text = "";
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                using (var b = new LinearGradientBrush(ClientRectangle, Color.FromArgb(24, 48, 92), Color.FromArgb(210, 120, 70), 35f)) e.Graphics.FillRectangle(b, ClientRectangle);
                using (var b = new SolidBrush(Color.FromArgb(90, 255, 255, 255)))
                    for (int x = 60; x < Width; x += 260) for (int y = 40; y < Height; y += 220) e.Graphics.FillEllipse(b, x, y, 110, 110);
            }

            protected override void OnMouseDown(MouseEventArgs e) { Application.Exit(); }
        }

        public static int Run()
        {
            bool created;
            using (new System.Threading.Mutex(true, "MacDockWidgetTest", out created))
            {
                if (!created) return 1;
                Application.EnableVisualStyles();
                Directory.CreateDirectory(Path.Combine(AppPaths.TestProfile, "scratch"));
                Program.Log("WIDGET TEST start, profile " + AppPaths.TestProfile);
                Theme.Refresh(); Motion.Refresh(); Typography.Configure(AppPaths.Config);
                var back = new Backdrop(); back.Show();
                DeskWidgets.Start();
                Application.Run(back);
                return 0;
            }
        }
    }
}
