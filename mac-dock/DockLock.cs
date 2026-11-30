// Dock position locks: one pinned icon ("Lock Position" in its menu) or the whole dock (Settings > Dock).
using System;
using System.Collections.Generic;
using System.Linq;

namespace MacDock
{
    sealed partial class DockForm
    {
        internal static bool LockAll { get { return SetCfg.GetBool("dock-lock-all", false); } }

        // Stored in dock.txt as "@dock-locked = target<target" ('<' can't occur in a path or an address).
        static List<string> LockedTargets()
        {
            return (SetCfg.Get("dock-locked") ?? "").Split(new[] { '<' }, StringSplitOptions.RemoveEmptyEntries).ToList();
        }

        static bool IsLocked(Item it)
        {
            return it.Entry != null && LockedTargets().Contains(it.Entry.Target, StringComparer.OrdinalIgnoreCase);
        }

        static void SetLocked(string target, bool on)
        {
            List<string> list = LockedTargets();
            list.RemoveAll(t => string.Equals(t, target, StringComparison.OrdinalIgnoreCase));
            if (on) list.Add(target);
            SetCfg.Set("dock-locked", list.Count > 0 ? string.Join("<", list.ToArray()) : null, true);
        }

        // The locked icons' places within their group, noted when a drag starts.
        readonly Dictionary<Item, int> lockedAt = new Dictionary<Item, int>();

        void NoteLocked()
        {
            lockedAt.Clear();
            foreach (var group in items.GroupBy(x => x.Section))
            {
                int i = 0;
                foreach (Item it in group) { if (IsLocked(it)) lockedAt[it] = i; i++; }
            }
        }

        // Puts the locked icons back in their places; the others fill in around them.
        void PinLocked()
        {
            foreach (var group in lockedAt.GroupBy(p => p.Key.Section).ToList())
            {
                List<Item> list = items.Where(x => x.Section == group.Key).ToList();
                if (list.Count == 0) continue;
                int start = items.IndexOf(list[0]);
                List<Item> order = list.Where(x => !lockedAt.ContainsKey(x)).ToList();
                foreach (var p in group.OrderBy(p => p.Value)) order.Insert(Math.Min(p.Value, order.Count), p.Key);
                for (int i = 0; i < order.Count; i++) items[start + i] = order[i];
            }
        }
    }
}
