// The right-click menu of a Launchpad tile: Open and Uninstall at the top level, everything else in submenus.

using System;
using System.Collections.Generic;

namespace MacDock
{
    sealed partial class MissionControl
    {
        List<MenuEntry> BuildTileMenu(Tile t)
        {
            var list = new List<MenuEntry>();
            if (t.IsFile) // a search result: nothing to arrange
            {
                list.Add(WithIcon("open", MenuEntry.Item("Open", null, () => LaunchTile(t))));
                list.Add(WithIcon("eye", MenuEntry.Item("Quick Look", "Ctrl+Y", () => LookAt(t))));
                return list;
            }
            bool topRow = LaunchpadPins.Contains(PinKey(t));
            MenuEntry pinRow = WithIcon(topRow ? "pin.slash" : "pin", MenuEntry.Item(topRow ? "Unpin from Top Row" : "Pin to Top Row", null, () => TogglePinRow(t)));
            if (t.Folder != null)
            {
                list.Add(WithIcon("folder.open", MenuEntry.Item("Open Folder", null, () => ShowFolder(t.Folder))));
                list.Add(pinRow);
                list.Add(WithIcon("pencil", MenuEntry.Item("Rename", null, () => { string n = t.Folder; ShowFolder(n); renaming = true; renameBuffer = n; })));
                list.Add(WithIcon("eye.slash", MenuEntry.Item("Hide Folder", null, () => HideFolder(t))));
                list.Add(MenuEntry.Sep());
                list.Add(WithIcon("folder.minus", MenuEntry.Item("Dissolve Folder", null, () => DissolveFolder(t))));
                return list;
            }

            list.Add(WithIcon("open", MenuEntry.Item("Open", null, () => LaunchTile(t))));
            if (Concealed(t)) // in the Hidden category or a search: unhide it, nothing to arrange
            {
                string inside = LaunchpadFolders.Of(t.Target);
                if (LaunchpadFolders.IsAppHidden(t.Target)) list.Add(WithIcon("eye", MenuEntry.Item("Unhide", null, () => SetAppHidden(t, false))));
                if (LaunchpadFolders.IsHidden(inside)) list.Add(WithIcon("eye", MenuEntry.Item("Unhide Folder \u201c" + inside + "\u201d", null, () => SetFolderHidden(inside, false))));
                list.Add(MenuEntry.Sep());
                list.Add(WithIcon("trash", MenuEntry.Item("Uninstall", null, () => UninstallTile(t))));
                return list;
            }
            list.Add(WithIcon("pencil", MenuEntry.Item("Rename", null, () => StartAppRename(t))));
            if (ItemNames.Get(t.Target) != null) list.Add(WithIcon("pencil", MenuEntry.Item("Reset Name", null, () => SetAppName(t, ""))));
            list.Add(MenuEntry.Sep());

            bool docked = IsPinned(t);
            list.Add(MenuEntry.Menu("Dock & Top Row", "dock", new List<MenuEntry>
            {
                WithIcon("dock", MenuEntry.Item(docked ? "Remove from Dock" : "Add to Dock", null, () => TogglePin(t))),
                pinRow
            }));

            var move = new List<MenuEntry>();
            string current = LaunchpadFolders.Of(t.Target);
            foreach (string name in LaunchpadFolders.Names())
            {
                string folder = name;
                if (!string.Equals(folder, current, StringComparison.OrdinalIgnoreCase) && !LaunchpadFolders.IsHidden(folder))
                    move.Add(WithIcon("folder", MenuEntry.Item(folder, null, () => MoveToFolder(t, folder))));
            }
            if (move.Count > 0) move.Add(MenuEntry.Sep());
            move.Add(WithIcon("folder.plus", MenuEntry.Item("New Folder", null, () => MoveToFolder(t, LaunchpadFolders.NewName()))));
            if (current != null) move.Add(WithIcon("folder.minus", MenuEntry.Item("Remove from Folder", null, () => MoveToFolder(t, null))));
            if (LaunchpadFolders.Shown) list.Add(MenuEntry.Menu("Move to Folder", "folder", move));
            list.Add(WithIcon("eye.slash", MenuEntry.Item("Hide App", null, () => SetAppHidden(t, true))));

            if (panelStyle)
            {
                var kinds = new List<MenuEntry>();
                string kind = AppCategories.Of(t.Target, t.Name);
                foreach (string name in PanelCategories)
                {
                    string next = name;
                    kinds.Add(new MenuEntry { Text = next, Action = () => SetAppCategory(t, next), Checked = next == kind });
                }
                list.Add(MenuEntry.Menu("Category", "grid", kinds));
            }

            // IconChoice lists its choices under a separator and an indented "Icon" header: keep just the choices.
            var icons = new List<MenuEntry>();
            IconChoice.AddMenu(icons, t.Target, t.Name, this);
            icons.RemoveRange(0, 2);
            foreach (MenuEntry e in icons) e.Text = e.Text.Trim();
            list.Add(MenuEntry.Menu("Icon", "photo", icons));

            list.Add(MenuEntry.Sep());
            list.Add(WithIcon("trash", MenuEntry.Item("Uninstall", null, () => UninstallTile(t))));
            return list;
        }

        static MenuEntry WithIcon(string icon, MenuEntry e) { e.Icon = icon; return e; }
    }
}
