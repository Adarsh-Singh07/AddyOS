// Renaming an app on its Launchpad tile. The name is only MacDock's (ItemNames, itemnames.txt, keyed by the app's id,
// shared with the dock): the app itself is never changed. Enter saves, Esc cancels, an empty name restores the original.

namespace MacDock
{
    sealed partial class MissionControl
    {
        Tile renameTile;
        bool renameAll; // the whole old name is selected: typing replaces it

        void StartAppRename(Tile t)
        {
            if (renaming) CommitRename();
            CommitAppRename();
            renameTile = t; renameAll = true;
            t.Edit = t.Shown;
            Activate();
            RedrawRename();
        }

        void TypeAppRename(char c)
        {
            if (c == '\b') renameTile.Edit = renameAll ? "" : DropLast(renameTile.Edit);
            else if (char.IsControl(c)) return;
            else if (renameAll) renameTile.Edit = c.ToString();
            else if (renameTile.Edit.Length < 40) renameTile.Edit += c;
            renameAll = false;
            RedrawRename();
        }

        void CommitAppRename()
        {
            if (renameTile == null) return;
            Tile t = renameTile;
            string name = t.Edit.Trim();
            CancelAppRename();
            if (name != t.Shown) SetAppName(t, name);
        }

        void CancelAppRename()
        {
            if (renameTile == null) return;
            renameTile.Edit = null; renameTile = null;
            RedrawRename();
        }

        // An empty name, or the app's own, removes the custom one.
        void SetAppName(Tile t, string name)
        {
            ItemNames.Set(t.Target, name == t.Name ? null : name);
            SortAllTiles();
            ApplyFilter();
            selected = -1; hover = -1;
            LayoutAll();
            if (DockForm.Instance != null) DockForm.Instance.Invalidate();
            RedrawRename();
        }

        void RedrawRename() { dirty = true; Kick(); }
    }
}
