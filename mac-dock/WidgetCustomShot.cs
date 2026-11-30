// "Custom Screenshot" dock widget: one click drags out a region; right-click offers size presets, the last region,
// a window and a delay. Capture is the shared ScreenCapture.cs.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace MacDock
{
    // Widgets that add their own entries to the dock's right-click menu.
    interface IWidgetMenu { void Menu(List<MenuEntry> list); }

    sealed class CustomShotWidget : DockWidget, IWidgetMenu
    {
        public override string Id { get { return "customshot"; } }
        public override string Name { get { return "Custom Screenshot"; } }
        public override string Desc { get { return "One click drags out the area to capture. Right-click for size presets, the last region, a window or a delay."; } }
        public override bool DefaultOn { get { return true; } }
        public override string Sig() { return ScreenCapture.CountdownLeft.ToString(); }

        public override void DrawTile(Graphics g, int s)
        {
            Plate(g, s, Color.FromArgb(10, 132, 255), Color.FromArgb(0, 84, 190));
            var white = Color.FromArgb(240, 255, 255, 255);
            var r = new RectangleF(s * 0.22f, s * 0.27f, s * 0.46f, s * 0.38f);
            using (var dash = new Pen(white, s * 0.04f) { DashStyle = DashStyle.Dash, DashPattern = new[] { 2.2f, 1.6f } })
                g.DrawRectangle(dash, r.X, r.Y, r.Width, r.Height);
            using (var pen = new Pen(white, s * 0.05f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                float x = r.Right, y = r.Bottom, a = s * 0.14f;
                g.DrawLine(pen, x - a, y, x + a, y);
                g.DrawLine(pen, x, y - a, x, y + a);
            }
            int left = ScreenCapture.CountdownLeft;
            if (left > 0) Txt(g, left.ToString(), s * 0.34f, FontStyle.Bold, Color.White, r, StringAlignment.Center, StringAlignment.Center, null);
        }

        public override bool Click()
        {
            if (ScreenCapture.CountdownLeft > 0) ScreenCapture.CancelCountdown();
            else Shoot(ShotKind.Region, 0, null);
            return true;
        }

        static void Shoot(ShotKind kind, int delaySeconds, string preset)
        {
            Widgets.ClosePopover();
            var t = new System.Windows.Forms.Timer { Interval = 350 }; // let the menu leave the screen
            t.Tick += (s, e) =>
            {
                t.Stop(); t.Dispose();
                ShotPicker.NextPreset = preset;
                ScreenCapture.Take(kind, delaySeconds, true, ScreenshotWidget.Done);
            };
            t.Start();
        }

        static IEnumerable<string> Presets() { return new[] { "1280x720", "1920x1080", "16:9", "4:3", "1:1" }.Concat(ShotPicker.Saved().Where(s => s != "1280x720" && s != "1920x1080")); }
        static string Label(string p) { return p.Replace("x", " × "); }

        public void Menu(List<MenuEntry> list)
        {
            foreach (string preset in Presets())
            {
                string p = preset;
                list.Add(MenuEntry.Item("Capture " + Label(p), null, () => Shoot(ShotKind.Region, 0, p)));
            }
            list.Add(MenuEntry.Sep());
            list.Add(MenuEntry.Item("Repeat Last Region", null, () => Shoot(ShotKind.Repeat, 0, null)));
            list.Add(MenuEntry.Item("Capture Window", null, () => Shoot(ShotKind.Window, 0, null)));
            foreach (int secs in new[] { 3, 5, 10 })
            {
                int d = secs;
                list.Add(MenuEntry.Item("Select Area After " + d + " s", null, () => Shoot(ShotKind.Region, d, null)));
            }
            list.Add(MenuEntry.Item("Open Screenshots Folder", null, ShotFolder.Open));
            list.Add(MenuEntry.Sep());
        }

        public override List<WidgetRow> Rows()
        {
            var l = new List<WidgetRow>();
            l.Add(WidgetRow.Title("Custom Screenshot"));
            l.Add(WidgetRow.Buttons(WidgetRow.B("Select area", () => Shoot(ShotKind.Region, 0, null)), WidgetRow.B("Repeat", () => Shoot(ShotKind.Repeat, 0, null)), WidgetRow.B("Window", () => Shoot(ShotKind.Window, 0, null))));
            l.Add(WidgetRow.Buttons(Presets().Take(3).Select(p => WidgetRow.B(Label(p), () => Shoot(ShotKind.Region, 0, p))).ToArray()));
            l.Add(WidgetRow.Buttons(WidgetRow.B("3 s", () => Shoot(ShotKind.Region, 3, null)), WidgetRow.B("5 s", () => Shoot(ShotKind.Region, 5, null)), WidgetRow.B("10 s", () => Shoot(ShotKind.Region, 10, null))));
            l.Add(WidgetRow.Buttons(WidgetRow.B("Open Screenshots folder", ShotFolder.Open)));
            return l;
        }
    }
}
