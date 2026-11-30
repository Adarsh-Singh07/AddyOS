// Cascading submenus for MenuPopup: a row with Sub entries opens a second frosted popup beside it on hover.
// The root menu alone watches for outside clicks and Esc and closes the whole chain.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class MenuEntry
    {
        public List<MenuEntry> Sub;
        public string Icon; // MenuGlyphs name, drawn where the check mark goes

        public static MenuEntry Menu(string text, string icon, List<MenuEntry> sub) { return new MenuEntry { Text = text, Icon = icon, Sub = sub }; }
    }

    sealed partial class MenuPopup
    {
        const int OpenDelayMs = 90, SwitchDelayMs = 220; // the longer delay lets the pointer cross other rows on its way in

        MenuPopup parentMenu, child;
        int childRow = -1, pendingRow = -1, pendingAt;

        MenuPopup Root { get { return parentMenu == null ? this : parentMenu.Root; } }

        // True while the screen point is on this menu or any submenu open from it.
        bool Covers(Point screen) { return box.Contains(screen) || (child != null && child.Covers(screen)); }

        void TrackSubmenu(int index)
        {
            // A row without a submenu closes the open one; off the menu altogether keeps it.
            int want = index < 0 ? childRow : entries[index].Sub != null ? index : -1;
            if (want == childRow) { pendingRow = childRow; return; }
            if (want != pendingRow) { pendingRow = want; pendingAt = Environment.TickCount; return; }
            if (unchecked(Environment.TickCount - pendingAt) >= (childRow < 0 ? OpenDelayMs : SwitchDelayMs)) OpenSubmenu(want);
        }

        void OpenSubmenu(int row)
        {
            if (closing || row == childRow) return;
            MenuPopup old = child;
            child = null;
            childRow = pendingRow = -1;
            if (old != null) old.Dismiss();
            if (row >= 0)
            {
                var menu = new MenuPopup(entries[row].Sub, new Point(box.Right, box.Top), barHeight, null, blurDivisor, bottomLimit);
                menu.parentMenu = this;
                menu.launchpadGlass = launchpadGlass; // same material as the menu it opens from
                // Right of this menu, or left when it would leave the screen; first item level with the parent row.
                Rectangle area = Screen.FromRectangle(box).Bounds;
                bool right = box.Right - 3 + menu.Width <= area.Right - 4;
                int x = right ? box.Right - 3 : Math.Max(area.Left + 4, box.Left - menu.Width + 3);
                int limit = Math.Min(area.Bottom - 4, bottomLimit);
                int y = Math.Max(area.Top + 4, Math.Min(box.Top + rows[row].Top - PadY, limit - menu.Height));
                menu.Bounds = new Rectangle(x, y, menu.Width, menu.Height);
                menu.anchor = new Point(right ? x : x + menu.Width, y); // the pop grows from the parent's side
                child = menu;
                childRow = pendingRow = row;
                menu.Show();
            }
            Redraw();
        }
    }
}
