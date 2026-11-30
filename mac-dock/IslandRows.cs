// Optional extra rows of widgets (up to 6): each row is its own Smart Stack. The stack code works on one row's state at a
// time; these wrappers put the wanted row's state in place, run it, and put the previous row back.
// Settings (dock.txt): island-rows (1 to 6), island-row2/3/4 (comma-separated card ids on those rows).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace MacDock
{
    static partial class IslandStackRows
    {
        public const int Max = 6;
        // Default cards of rows 2 to 6 (no card appears in two of them); everything else starts on row 1. With fewer rows
        // shown, the cards of the later ones join the last row.
        static readonly string[] Defaults =
        {
            "calendar,weather,battery,system,storage,network,month",
            "controls,rings,screentime,note,countdown,quote,reminders",
            "converter,recentfiles,recentplayed,yearprogress",
            "memories,photo,sun,moonphase",
            "tips,word",
        };
        // What the user asked for in Settings.
        public static int Requested
        {
            get { int n; return int.TryParse(SetCfg.Get("island-rows"), out n) ? Math.Max(1, Math.Min(Max, n)) : 1; }
        }
        public static int Limit = Max;  // how many fit the screen (set by the island)
        public static int Count { get { return Math.Min(Requested, Limit); } }
        public static int Current;      // the row the stack code is working on

        static List<string> Split(string list) { return list.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).ToList(); }

        // What the user stored for a row. Row 4's default from when four was the most counts as not chosen, so its cards
        // can spread over rows 5 and 6.
        static string Saved(int row)
        {
            string v = SetCfg.Get("island-row" + (row + 1));
            return row == 3 && v == "converter,recentfiles,recentplayed,memories,photo,tips,word,yearprogress,sun,moonphase" ? null : v;
        }

        static List<string> Cards(int row) // row 1..3
        {
            string saved = Saved(row);
            if (saved != null) return Split(saved);
            // a default list never takes back a card the user placed on another row
            List<string> l = Split(Defaults[row - 1]);
            for (int other = 1; other < Max; other++)
            {
                string theirs = other == row ? null : Saved(other);
                if (theirs != null) l.RemoveAll(Split(theirs).Contains);
            }
            return l;
        }

        // The row a card is set to, whether or not that row is shown.
        public static int Assigned(string id)
        {
            for (int r = Max - 1; r > 0; r--) if (Cards(r).Contains(id)) return r;
            return 0;
        }

        // Where it shows: cards of rows that are off or don't fit join the last row shown.
        public static int RowOf(string id) { int n = Count; return n < 2 ? 0 : Math.Min(Assigned(id), n - 1); }

        public static void SetRow(string id, int row)
        {
            var lists = new List<string>[Max];
            for (int r = 1; r < Max; r++) { lists[r] = Cards(r); lists[r].Remove(id); }
            if (row > 0 && row < Max) lists[row].Add(id);
            for (int r = 1; r < Max; r++) SetCfg.Set("island-row" + (r + 1), string.Join(",", lists[r].ToArray()), false);
        }
    }

    sealed partial class IslandForm
    {
        sealed class RowState
        {
            public string Id, AtId;
            public int At, WheelSum, Alpha, SlidesCount;
            public Spring Pos = new Spring(0);
            public Rectangle Rect;
            public bool Down, Dragging;
            public float DragY, DragFrom, SlidesScale;
            public double Vel, VelT, VelPos, HoldT;
            public long WheelT;
            public RectangleF Pill, Area, SlidesArea;
            public List<IIslandCard> Drawn;
            public Dictionary<string, Surface> Slides = new Dictionary<string, Surface>();
            public Dictionary<string, double> SlideAt = new Dictionary<string, double>();
        }

        RowState[] rowStates;
        int pressedRow, gestureRow, movingRows;

        void UseRow(int next)
        {
            if (next == IslandStackRows.Current) return;
            if (rowStates == null) rowStates = Enumerable.Range(0, IslandStackRows.Max).Select(i => new RowState()).ToArray();
            RowState s = rowStates[IslandStackRows.Current];
            s.Id = stackId; s.AtId = stackAtId; s.At = stackAt; s.WheelSum = stackWheelSum; s.Alpha = stackAlpha; s.SlidesCount = slidesCount;
            s.Pos = stackPos; s.Rect = stackRect; s.Down = stackDown; s.Dragging = stackDragging; s.DragY = stackDragY; s.DragFrom = stackDragFrom;
            s.SlidesScale = slidesScale; s.Vel = stackVel; s.VelT = stackVelT; s.VelPos = stackVelPos; s.HoldT = holdT; s.WheelT = stackWheelT;
            s.Pill = stackPill; s.Area = stackArea; s.SlidesArea = slidesArea; s.Drawn = drawnCards; s.Slides = slides; s.SlideAt = slideAt;
            s = rowStates[next];
            stackId = s.Id; stackAtId = s.AtId; stackAt = s.At; stackWheelSum = s.WheelSum; stackAlpha = s.Alpha; slidesCount = s.SlidesCount;
            stackPos = s.Pos; stackRect = s.Rect; stackDown = s.Down; stackDragging = s.Dragging; stackDragY = s.DragY; stackDragFrom = s.DragFrom;
            slidesScale = s.SlidesScale; stackVel = s.Vel; stackVelT = s.VelT; stackVelPos = s.VelPos; holdT = s.HoldT; stackWheelT = s.WheelT;
            stackPill = s.Pill; stackArea = s.Area; slidesArea = s.SlidesArea; drawnCards = s.Drawn; slides = s.Slides; slideAt = s.SlideAt;
            IslandStackRows.Current = next;
        }

        T OnRow<T>(int r, Func<T> act)
        {
            int before = IslandStackRows.Current;
            UseRow(r);
            try { return act(); }
            finally { UseRow(before); }
        }

        // Rows with something to show.
        List<int> FilledRows()
        {
            var l = new List<int>();
            for (int r = 0; r < IslandStackRows.Count; r++) if (OnRow(r, () => IslandStack.Shown().Count > 0)) l.Add(r);
            return l;
        }

        int RowGap { get { return CardGap; } }

        // Rows that fit between the panel header and the bottom of the screen (or of the island canvas), keeping room for
        // at least one line of notifications.
        void FitRowLimit()
        {
            Screen screen = TopBar.BarScreen();
            double tallest = Math.Min(CanvasH - 8, screen.Bounds.Height / (double)IslandCfg.Scale - 12);
            double used = HeaderH + ToggleH + TabH + IslandTheme.CardInset - 2 + DotsH + 44 * Ds + NowStripHeight;
            int slot = IslandCfg.CardSlot(Ds);
            IslandStackRows.Limit = Math.Max(1, Math.Min(IslandStackRows.Max, (int)((tallest - used + RowGap) / Math.Max(1, slot + RowGap))));
        }

        int RowAt(Point p)
        {
            for (int r = 1; r < IslandStackRows.Count; r++) if (OnRow(r, () => stackRect.Contains(p))) return r;
            return 0;
        }

        // Is this the card in front on either row?
        bool CardCurrent(string id)
        {
            for (int r = 0; r < IslandStackRows.Count; r++) if (OnRow(r, () => stackId == id)) return true;
            return false;
        }

        int StackHeight()
        {
            FitRowLimit();
            int n = IslandStackRows.Count < 2 ? (IslandStack.Shown().Count > 0 ? 1 : 0) : FilledRows().Count;
            return n == 0 ? 0 : n * StackSlot + (n - 1) * RowGap + StackFoot;
        }

        int DrawStack(Graphics g, RectangleF pill, float y, int alpha)
        {
            FitRowLimit();
            int n = IslandStackRows.Count;
            if (IslandStackRows.Current >= n) UseRow(0);
            // rows that are not shown can't be clicked or held
            if (rowStates != null)
                for (int r = n; r < IslandStackRows.Max; r++)
                    if (r != IslandStackRows.Current) { rowStates[r].Rect = Rectangle.Empty; rowStates[r].Down = rowStates[r].Dragging = false; }
            if (n < 2) return DrawStackRow(g, pill, y, alpha);
            int active = IslandStackRows.Current, slot = 0;
            Rectangle thumb = Rectangle.Empty, scrub = Rectangle.Empty;
            for (int r = 0; r < n; r++)
            {
                int row = r, first = hits.Count;
                int used = OnRow(row, () => DrawStackRow(g, pill, y + slot * (StackSlot + RowGap), alpha));
                if (used > 0) slot++;
                if (!thumbRect.IsEmpty) thumb = thumbRect;
                if (!scrubRect.IsEmpty) scrub = scrubRect;
                // a button acts on the row it is drawn in
                for (int i = first; i < hits.Count; i++)
                {
                    Hit h = hits[i];
                    Action inner = h.Click;
                    h.Click = () => { int before = IslandStackRows.Current; UseRow(row); try { inner(); } finally { if (!editing) UseRow(before); } };
                }
            }
            thumbRect = thumb; scrubRect = scrub;
            UseRow(active);
            return StackHeight();
        }

        bool StepStack(double dt)
        {
            if (editing || IslandStackRows.Count < 2) { movingRows = 0; return StepStackRow(dt); }
            movingRows = 0;
            for (int r = 0; r < IslandStackRows.Count; r++) if (OnRow(r, () => StepStackRow(dt))) movingRows |= 1 << r;
            return movingRows != 0;
        }

        bool PaintStack()
        {
            if (IslandStackRows.Count < 2) return PaintStackRow();
            if (movingRows == 0) return false;
            for (int r = 0; r < IslandStackRows.Count; r++) if ((movingRows & (1 << r)) != 0 && !OnRow(r, () => PaintStackRow())) return false;
            return true;
        }

        void DropSlides()
        {
            DropSlidesRow();
            if (rowStates != null) for (int r = 0; r < IslandStackRows.Max; r++) if (r != IslandStackRows.Current) OnRow(r, () => { DropSlidesRow(); return true; });
        }

        bool StackMouseDown(MouseEventArgs e)
        {
            pressedRow = editing ? IslandStackRows.Current : RowAt(e.Location);
            return OnRow(pressedRow, () => StackMouseDownRow(e));
        }

        bool StackMouseMove(MouseEventArgs e) { return OnRow(pressedRow, () => StackMouseMoveRow(e)); }
        bool StackMouseUp(MouseEventArgs e) { return OnRow(pressedRow, () => StackMouseUpRow(e)); }

        bool StackWheel(int delta) { return OnRow(RowAt(wheelAt), () => StackWheelRow(delta)); }

        // A long press on either row opens edit mode for that row's cards, and its state stays in place until Done.
        bool HoldDue()
        {
            if (editing) return false;
            for (int r = 0; r < IslandStackRows.Count; r++)
                if (OnRow(r, () => stackDown && !stackDragging && IslandTime.Now - holdT >= HoldSeconds)) { UseRow(r); return true; }
            return false;
        }

        void LockGesture(bool vertical)
        {
            gestureRow = RowAt(wheelAt);
            OnRow(gestureRow, () => { LockGestureRow(vertical); return true; });
        }

        bool StepGesture(double dt) { return OnRow(gestureRow, () => StepGestureRow(dt)); }
        void EndGesture() { OnRow(gestureRow, () => { EndGestureRow(); return true; }); }
    }

    sealed partial class SettingsForm
    {
        void RowSettings(SetCard card)
        {
            PickerRow(card, "Widget rows", new[] { "1", "2", "3", "4", "5", "6" }, IslandStackRows.Requested - 1, n =>
            {
                SetCfg.Set("island-rows", n == 0 ? null : (n + 1).ToString(), false);
                IslandForm.RefreshSize(); // the open island takes the new number of rows at once
                OnUi(() => BuildPage(current));
                return true;
            }, "Could not save the number of rows.");
            if (IslandStackRows.Limit < IslandStackRows.Requested)
                Note("This screen fits " + IslandStackRows.Limit + (IslandStackRows.Limit == 1 ? " row" : " rows") + "; cards of the other rows join the last one shown.");
        }

        void RowCardLists()
        {
            Head("Which row each card is on");
            SetCard c = NewCard();
            var rows = new string[IslandStackRows.Requested];
            for (int i = 0; i < rows.Length; i++) rows[i] = "Row " + (i + 1);
            foreach (string id in IslandCardOrder.All())
            {
                string card = id;
                PickerRow(c, IslandCardOrder.Name(card), rows, Math.Min(IslandStackRows.Assigned(card), rows.Length - 1), n =>
                {
                    IslandStackRows.SetRow(card, n);
                    OnUi(() => BuildPage(current));
                    return true;
                }, "Could not move the card.");
            }
        }

        // Test hooks: the open window's "Widget rows" picker.
        public static Control TestRowPicker() { return instance == null || instance.IsDisposed ? null : FindRowPicker(instance); }
        public static int TestPickerIndex(Control picker) { return ((SetPicker)picker).Index; }
        static Control FindRowPicker(Control root)
        {
            var p = root as SetPicker;
            if (p != null && p.Options.Length == IslandStackRows.Max && p.Options[0] == "1" && p.Options[5] == "6") return p;
            foreach (Control child in root.Controls) { Control found = FindRowPicker(child); if (found != null) return found; }
            return null;
        }
    }
}
