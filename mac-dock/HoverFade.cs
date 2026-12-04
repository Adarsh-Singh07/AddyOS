// The shared hover highlight of MacDock's app windows: a soft rounded-rectangle wash over whatever is under the pointer,
// fading in and out at the monitor's refresh rate.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MacDock
{
    sealed class HoverFade
    {
        sealed class Item { public string Key; public Rectangle R; public float Radius, A; public bool On; }

        readonly List<Item> items = new List<Item>();
        readonly Control owner;
        VsyncDriver driver;
        readonly FrameClock clock = new FrameClock();
        bool running;

        public HoverFade(Control owner)
        {
            this.owner = owner;
            owner.Disposed += (s, e) => { if (driver != null) driver.Dispose(); };
        }

        // Call at the end of OnPaint with what is under the pointer now (id null: nothing). A negative radius means the usual 8 px.
        public void Paint(Graphics g, string id, Rectangle r, float radius = -1)
        {
            string key = id == null || r.Width < 3 || r.Height < 3 ? null : id + "|" + r.Width + "x" + r.Height;
            Item now = null;
            foreach (Item i in items) { i.On = i.Key == key; if (i.On) now = i; }
            if (key != null && now == null) items.Add(now = new Item { Key = key, On = true });
            if (now != null)
            {
                now.R = r;
                now.Radius = Math.Min(radius < 0 ? 8 * Dpi.Of(Screen.FromControl(owner)) : radius, Math.Min(r.Width, r.Height) / 2f);
            }
            SmoothingMode before = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            bool moving = false;
            foreach (Item i in items)
            {
                moving |= i.A != (i.On ? 1 : 0);
                if (i.A <= 0) continue;
                var box = new RectangleF(i.R.X + 0.5f, i.R.Y + 1, i.R.Width - 1, i.R.Height - 2); // a clean gap between rows
                float d = Math.Max(1, Math.Min(i.Radius * 2, Math.Min(box.Width, box.Height)));
                using (var p = new GraphicsPath())
                using (var b = new SolidBrush(Color.FromArgb((int)Math.Round((Theme.Light ? 14 : 22) * i.A), Theme.Light ? Color.Black : Color.White)))
                {
                    p.AddArc(box.X, box.Y, d, d, 180, 90); p.AddArc(box.Right - d, box.Y, d, d, 270, 90);
                    p.AddArc(box.Right - d, box.Bottom - d, d, d, 0, 90); p.AddArc(box.X, box.Bottom - d, d, d, 90, 90); p.CloseFigure();
                    g.FillPath(b, p);
                }
            }
            g.SmoothingMode = before;
            if (!moving || running) return;
            if (driver == null) driver = new VsyncDriver(owner, Step);
            running = true; clock.Reset(); driver.Wake();
        }

        void Step()
        {
            if (owner.IsDisposed) return;
            float dt = (float)clock.Next();
            bool moving = false;
            for (int n = items.Count - 1; n >= 0; n--)
            {
                Item i = items[n];
                float to = i.On ? 1 : 0;
                if (i.A != to)
                {
                    i.A = i.On ? Math.Min(1, i.A + dt / 0.12f) : Math.Max(0, i.A - dt / 0.18f);
                    owner.Invalidate(i.R);
                    moving |= i.A != to;
                }
                if (!i.On && i.A <= 0) items.RemoveAt(n);
            }
            if (!moving) { running = false; driver.Sleep(); }
        }
    }
}
