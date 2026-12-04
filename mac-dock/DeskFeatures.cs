// Full features on the desktop: the expanded view opens the Island's own detail view for that widget (same code,
// same options and data), and the desktop calendar shows the Island's holidays.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace MacDock
{
    sealed partial class IslandForm
    {
        public static bool HasSheet(string id) { IslandForm f = live; if (f == null || f.IsDisposed || !Enabled) return false; f.EnsureCards(); return IslandSheet.Has(id); }

        // The Island's view for a card, with all it can do, opening where the widget is.
        public static bool OpenSheetFromDesk(string id, DeskWindow from)
        {
            Rectangle tile = from.Bounds;
            if (!HasSheet(id)) return false;
            IslandForm f = live;
            float us = IslandCfg.Scale;
            int w = (int)(tile.Width / us), h = (int)(tile.Height / us);
            sheetOwner = f;
            IslandSheet.HandBack = null;
            IslandSheet.BackToStack = null;
            IslandSheet.DeskHome = tile;
            IslandSheet.DeskFrom = from;
            try { return IslandSheet.Open(id, w, h, w, h, Ds) != null; }
            finally { IslandSheet.DeskHome = Rectangle.Empty; IslandSheet.DeskFrom = null; }
        }
    }

    sealed partial class IslandForm
    {
        public static void NewEventFromDesk(DateTime day, Rectangle tile) { EventSheet(tile, () => IslandSheet.OpenEditor(day)); }

        static void EventSheet(Rectangle tile, Action editor)
        {
            IslandForm f = live;
            if (f == null || f.IsDisposed || !Enabled) return;
            f.EnsureCards();
            float us = IslandCfg.Scale;
            sheetOwner = f;
            IslandSheet.HandBack = null;
            IslandSheet.BackToStack = null;
            IslandSheet.DeskHome = tile;
            try { if (IslandSheet.Open("calendar", (int)(tile.Width / us), (int)(tile.Height / us), (int)(tile.Width / us), (int)(tile.Height / us), Ds) is IslandSheet) editor(); }
            finally { IslandSheet.DeskHome = Rectangle.Empty; }
        }
    }

    sealed partial class IslandForm
    {
        public static void NoteFromDesk(NoteItem n, Rectangle tile)
        {
            IslandForm f = live;
            if (f == null || f.IsDisposed || !Enabled) { OpenQuickNoteFromTile(); return; }
            f.EnsureCards();
            float us = IslandCfg.Scale;
            sheetOwner = f;
            IslandSheet.HandBack = null;
            IslandSheet.BackToStack = null;
            IslandSheet.DeskHome = tile;
            try
            {
                IslandSheet sheet = IslandSheet.Open("note", (int)(tile.Width / us), (int)(tile.Height / us), (int)(tile.Width / us), (int)(tile.Height / us), Ds);
                var view = sheet == null ? null : sheet.View as QuickNoteView;
                if (view != null) view.Compose(n);
            }
            finally { IslandSheet.DeskHome = Rectangle.Empty; }
        }

        public static void EditEventFromDesk(LocalEvent e, Rectangle tile) { EventSheet(tile, () => IslandSheet.OpenEditor(e)); }
    }

    sealed partial class IslandSheet
    {
        public static void OpenEditor(DateTime day)
        {
            if (!IsOpen) return;
            var calendar = open.View as CalendarView;
            if (calendar != null) open.Show(new EventEditView(calendar, day));
        }
    }

    static partial class DeskArt
    {
        // The Island view that is this widget's large view; null when there is none (the widget's own is used).
        public static string SheetFor(DeskItem i)
        {
            if (i.Type != "islandcard" && !IslandLook) return null;
            string id;
            switch (i.Type)
            {
                case "calendar": case "agenda": id = "calendar"; break;
                case "weather": id = "weather"; break;
                case "reminders": id = "reminders"; break;
                case "notes": id = "note"; break;
                case "music": case "applemusic": id = "media"; break;
                case "system": id = "system"; break;
                case "battery": id = "battery"; break;
                case "clock": case "digital": case "worldclock": id = "worldclock"; break;
                case "timer": id = "multitimer"; break;
                case "activity": id = "rings"; break;
                case "netdisk": id = "network"; break;
                case "actions": id = "tools"; break;
                case "pcmanager": id = "pcmanager"; break;
                case "activitymon": id = "activitymon"; break;
                case "quicklook": id = "quicklook"; break;
                case "calculator": id = "calculator"; break;
                case "islandcard": id = CardsFor(i)[0]; break;
                default: return null;
            }
            return IslandForm.HasSheet(id) ? id : null;
        }

        public static string ViewState { get { return CityState + CanUndo + undoAt + TipShift + iconVersion + listVersion; } }

        static void Holiday(Graphics g, DateTime month)
        {
            var named = new List<string>();
            for (DateTime d = month; d.Month == month.Month; d = d.AddDays(1))
            {
                string name = Holidays.NameOn(d);
                if (name != null) named.Add(d.Day + " " + name);
            }
            if (named.Count > 0) T(g, "Holidays: " + string.Join("  ·  ", named.ToArray()), 11.5f, false, Orange, 28, 538, 464, 18);
        }
    }
}
