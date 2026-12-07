// "Quick Actions": the Island's tools on the desktop. Each button calls the Island's own code, nothing is repeated here.

using System;
using System.Collections.Generic;
using System.Drawing;

namespace AddyOS
{
    static partial class DeskArt
    {
        static readonly string[] ActionNames = { "Note", "Screenshot", "Record", "Addy", "Timers", "Reminder" };

        static void Actions(Graphics g, RectangleF area, int cols, List<KeyValuePair<RectangleF, Action>> hits)
        {
            Action[] act =
            {
                () => IslandForm.OpenQuickNoteFromTile(),
                () => After(() => ScreenCapture.Take(ShotKind.Region, 0, true)),
                () => After(() => ScreenCapture.ToggleRecord()),
                () => After(() => { if (IslandForm.OpenAddy(false, "quick-actions") == null) Program.Log("Quick Actions: Addy is off or the Island is not running"); }),
                () => After(() => { if (IslandForm.CanOpenTimers) IslandForm.OpenTimersFromBar(); else Program.Log("Quick Actions: Island timers are off"); }),
                () => After(() => { string t = RenameBox.Show("", "New reminder"); if (!string.IsNullOrWhiteSpace(t)) { IslandNotes.Add(t.Trim()); IslandForm.DeskRemindersChanged(); } }),
            };
            int rows = (ActionNames.Length + cols - 1) / cols;
            float w = area.Width / cols, h = area.Height / rows;
            for (int k = 0; k < ActionNames.Length; k++)
            {
                float cx = area.X + (k % cols) * w + w / 2, top = area.Y + (k / cols) * h;
                bool names = h > 60;
                float rad = Math.Min(w, names ? h - 26 : h) / 2 - 2, cy = top + (names ? rad + 2 : h / 2);
                Dot(g, Faint, cx, cy, rad);
                float s = rad / 19;
                if (k == 0) MenuGlyphs.Draw(g, "pencil", cx, cy, s, Yellow);
                else if (k == 1) CcGlyphs.Draw(g, "shot", cx, cy, s, Ink);
                else if (k == 2) CcGlyphs.Draw(g, "rec", cx, cy, s, Red);
                else if (k == 3) AddyOrb.Draw(g, cx, cy, rad * 1.5f, 1.3, 0, 255);
                else if (k == 4) CcGlyphs.Draw(g, "timer", cx, cy, s, Orange);
                else ListIcon(g, cx, cy, rad * 0.62f);
                if (names) T(g, ActionNames[k], 12, false, Ink, cx - w / 2, cy + rad + 4, w, 17, StringAlignment.Center);
                Hit(hits, new RectangleF(cx - rad, cy - rad, rad * 2, rad * 2), act[k]);
            }
        }

        static void ActionsTile(Graphics g, RectangleF r, int size, List<KeyValuePair<RectangleF, Action>> hits)
        {
            if (size == 0) Actions(g, new RectangleF(10, 10, r.Width - 20, r.Height - 20), 2, hits);
            else Actions(g, new RectangleF(12, 12, r.Width - 24, r.Height - 20), 3, hits);
        }
    }
}
