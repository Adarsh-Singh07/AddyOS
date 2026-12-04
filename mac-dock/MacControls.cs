// Shared macOS behaviour for MacDock's apps: buttons act on release and darken while held, text fields get the macOS
// menu instead of Windows' own, and scrolling areas get the thin overlay scroll bar.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MacDock
{
    partial class MacWindow
    {
        Rectangle armed;
        Action armedRun;
        bool inside;

        // Press now, act on release inside the same button.
        protected void Arm(Rectangle r, Action run) { armed = r; armedRun = run; inside = true; Invalidate(r); }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (armedRun != null && armed.Contains(e.Location) != inside) { inside = !inside; Invalidate(armed); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            Action run = armedRun; armedRun = null;
            if (run == null) return;
            Invalidate(armed);
            if (armed.Contains(e.Location)) { Cross(); run(); }
        }

        protected void PaintPress(Graphics g)
        {
            if (armedRun == null || !inside) return;
            using (GraphicsPath p = Round(armed, Math.Min(P(8), armed.Height / 2f)))
            using (var b = new SolidBrush(Color.FromArgb(40, Theme.Light ? Color.Black : Color.White))) g.FillPath(b, p);
        }

        // ---------- hover ----------
        HoverFade hoverFade;
        protected void PaintHover(Graphics g, string id, Rectangle r, float radius = -1) { (hoverFade ?? (hoverFade = new HoverFade(this))).Paint(g, id, r, radius); }

        // ---------- text fields ----------
        internal static void MacText(Control owner, TextBox box)
        {
            MenuPopup popup = null;
            var stub = new ContextMenuStrip();
            stub.Items.Add("-");
            stub.Opening += (s, e) =>
            {
                e.Cancel = true;
                Func<string, bool, Action, MenuEntry> row = (text, on, act) => MenuEntry.Item(text, null, on ? () => { if (!box.IsDisposed) owner.BeginInvoke(act); } : (Action)null);
                bool some = box.SelectionLength > 0, write = !box.ReadOnly;
                var list = new List<MenuEntry>
                {
                    row("Cut", some && write, box.Cut),
                    row("Copy", some, box.Copy),
                    row("Paste", write, box.Paste),
                    MenuEntry.Sep(),
                    row("Select All", box.TextLength > 0, box.SelectAll)
                };
                Point at = Cursor.Position;
                owner.BeginInvoke((Action)(() =>
                {
                    if (popup != null && !popup.IsDisposed) popup.Close();
                    popup = new MenuPopup(list, at, 0, () => popup = null);
                    popup.Show();
                }));
            };
            box.ContextMenuStrip = stub;
            box.Disposed += (s, e) => stub.Dispose();
        }

        void DressText(Control parent)
        {
            foreach (Control c in parent.Controls)
                if (c is TextBox) MacText(this, (TextBox)c); else DressText(c);
        }

        // ---------- overlay scroll bars ----------
        protected OverlayScrollbar Scroller(Func<int> content, Func<int> view, Func<int> offset, Action<int> set)
        {
            var bar = new OverlayScrollbar(content, view, offset, (to, glide) =>
            {
                set((int)Math.Round(Math.Max(0, Math.Min(Math.Max(0, content() - view()), to))));
                Invalidate();
            });
            Controls.Add(bar);
            bar.BringToFront();
            return bar;
        }

        protected void Place(OverlayScrollbar bar, Rectangle area)
        {
            if (bar == null) return;
            bar.Visible = area.Height > 0;
            bar.SetBounds(area.Right - P(12), area.Y, P(12), area.Height);
        }
    }
}
