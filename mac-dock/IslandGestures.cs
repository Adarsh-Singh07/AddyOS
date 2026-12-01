// Two-finger touchpad gestures on the island, read from the precision touchpad's high-resolution wheel messages.
// Down expands, up collapses or dismisses; up and down over the Smart Stack moves between its cards, sideways between tabs, dismisses a
// notification, or scrubs / skips on Now Playing. Content follows the fingers and settles with springs.
// A notched mouse wheel keeps its old behaviour. Settings (dock.txt): island-gestures, island-gesture-natural.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class IslandForm
    {
        enum Gesture { None, Pending, Rows, Scrub, Skip, Cards, Tabs, Notif, Pill, List }

        const double GestureQuiet = 0.12;   // no events for this long: the fingers (and their inertia) are done
        const float PxPerUnit = 0.5f;       // wheel units to screen pixels

        Gesture gesture = Gesture.None;
        double gestureT, gestureV;          // last event time; smoothed speed along the locked axis, units/s
        float gx, gy;                       // travel since the start, canvas units, +x right, +y down
        bool gestureVertical, gestureShut, gestureScrub, notifOut, gestureFlip;
        float gestureFrom;                  // stack position or scrub position at the start
        double gestureW, gestureH;          // pill size at the start of a vertical drag
        float listAt;                       // travel already given to the clipboard or shelf list
        const double CardTail = 0.25;       // after a card swipe, same-way events this close are still that swipe
        double tailT;                       // last event of a swipe that has already moved a card
        int tailSign, lastDeltaSign;
        Spring gestureX = new Spring(0), nudgeX = new Spring(0); // offsets of the tab body / popup, and of the media card

        static bool GesturesOn { get { return SetCfg.GetBool("island-gestures", true); } }

        // Windows' ScrollDirection: 0 (default) makes content follow the fingers.
        internal static bool SystemNaturalScroll()
        {
            try
            {
                object v = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\PrecisionTouchPad", "ScrollDirection", 0);
                return !(v is int) || (int)v == 0;
            }
            catch { return true; }
        }

        // Wheel deltas already carry the Windows direction; an override that differs from it flips them.
        static bool GestureFlipped()
        {
            string v = SetCfg.Get("island-gesture-natural");
            return v != null && (v == "on") != SystemNaturalScroll();
        }

        // Rubber band: follows 1:1 at first, then resists, never past "limit".
        static float Rubber(float x, float limit) { return x * limit / (limit + Math.Abs(x)); }

        // True when the message was taken as part of a touchpad gesture.
        bool GestureWheel(ref Message m)
        {
            int delta = (short)((m.WParam.ToInt64() >> 16) & 0xFFFF);
            bool horizontal = m.Msg == 0x020E;
            if (!GesturesOn || delta == 0 || editing) return false;
            double now = IslandTime.Now, since = now - gestureT;
            if (gesture == Gesture.None || since > GestureQuiet)
            {
                if (gesture != Gesture.None) EndGesture();
                if (Math.Abs(delta) >= 120) // a mouse wheel notch, or the first step of a fast flick
                {
                    if (!horizontal && OnRow(RowAt(wheelAt), () => stackRect.Contains(wheelAt))) { tailT = stackScrollT = now; tailSign = Math.Sign(delta); }
                    return false;
                }
                // A hiccup or the fading inertia of that swipe must not move a second card.
                if (!horizontal && now - tailT < CardTail && Math.Sign(delta) == tailSign) { tailT = stackScrollT = now; lastHover = DateTime.Now; return true; }
                gesture = Gesture.Pending;
                gx = gy = 0; gestureV = 0; listAt = 0;
                gestureFlip = GestureFlipped();
                since = GestureQuiet;
            }
            gestureT = now;
            lastDeltaSign = Math.Sign(delta);
            lastHover = DateTime.Now;

            int d = gestureFlip ? -delta : delta;
            float step = (horizontal ? -d : d) * PxPerUnit / IslandCfg.Scale;
            if (horizontal) gx += step; else gy += step;

            if (gesture == Gesture.Pending)
            {
                if (Math.Max(Math.Abs(gx), Math.Abs(gy)) >= 6) LockGesture(Math.Abs(gy) > Math.Abs(gx));
            }
            if (gesture != Gesture.Pending && horizontal != gestureVertical)
            {
                double speed = step / Math.Max(0.006, Math.Min(GestureQuiet, since));
                gestureV = gestureV * 0.6 + speed * 0.4;
                if (gesture == Gesture.Rows) OnHorizontalWheel((int)(step * 2 * IslandCfg.Scale));
            }
            if (gesture == Gesture.Cards) stackScrollT = now;
            // A card swipe only moves the cached cards; Wake() would force a full repaint on every touchpad event.
            if (gesture == Gesture.Cards || gesture == Gesture.Tabs || gesture == Gesture.Pending) StartFrames(); else Wake();
            return true;
        }

        void LockGestureRow(bool vertical)
        {
            gestureVertical = vertical;
            Point p = wheelAt;
            if (vertical)
            {
                // Over the stack, up and down moves between cards (anywhere else it still opens and closes the island).
                if (mode == Mode.Panel && HomeTab && IslandStack.On && stackRect.Contains(p) && IslandStack.Shown().Count > 0) // a lone card gives a little and settles
                {
                    // Starts where the card is now (it may still be moving), without jumping by the travel used to lock.
                    gesture = Gesture.Cards; stackDragging = true; stackVel = 0; gestureFrom = (float)stackPos.Value + gy / StackPitch;
                    return;
                }
                int listTop = HeaderH + InsertHeight() + ToggleH + TabH;
                if (mode == Mode.Panel && (clipTab || shelfTab) && p.Y > listTop) { gesture = Gesture.List; return; }
                gesture = Gesture.Pill;
                gestureW = curW; gestureH = curH;
                return;
            }
            if (mode == Mode.Notif || mode == Mode.Toast) { gesture = Gesture.Notif; notifOut = false; return; }
            if (mode != Mode.Panel) { gesture = Gesture.None; return; }

            if (HomeTab && IslandStack.On && stackRect.Contains(p))
            {
                List<IIslandCard> l = IslandStack.Shown();
                bool onCard = l.Count > 0;
                if (onCard && l[StackIndex(l)].Id == "media" && Feed.Media != null)
                {
                    MediaTimeline t = MediaFeed.Timeline;
                    if (t != null && t.CanSeek && scrubRect.Contains(p))
                    {
                        gesture = Gesture.Scrub; scrubbing = gestureScrub = true;
                        gestureFrom = (float)Math.Max(0, Math.Min(1, t.Now / Math.Max(0.001, t.Duration)));
                        scrubAt = gestureFrom; dragDirty = true;
                    }
                    else gesture = Gesture.Skip;
                    return;
                }
            }
            Point at = p;
            foreach (RowRect r in rowRects)
                if (r.Rect.Contains(at)) { gesture = Gesture.Rows; return; } // the row's own swipe-to-dismiss
            gesture = Gesture.Tabs;
            BeginTabDrag(); gestureFrom = (float)tabPos.Value + gx / TabPage; // without jumping by the travel used to lock
        }

        // Once per frame, after the pill's springs.
        bool StepGestureRow(double dt)
        {
            if (gestureShut)
            {
                NativeMethods.POINT cp;
                NativeMethods.GetCursorPos(out cp);
                Point p = PointToClient(new Point(cp.X, cp.Y));
                if (Math.Abs(p.X - CanvasW / 2) > curW / 2 + 6 || p.Y > curH + 8) gestureShut = false;
            }
            if (gesture != Gesture.None && IslandTime.Now - gestureT > GestureQuiet) EndGesture();

            bool held = false;
            switch (gesture)
            {
                case Gesture.Scrub:
                    double at = Math.Max(0, Math.Min(1, gestureFrom + gx / Math.Max(1, scrubRect.Width)));
                    if (at != scrubAt) { scrubAt = at; dragDirty = true; }
                    held = true; break;
                case Gesture.Skip: nudgeX.Snap(Rubber(gx, 140)); held = true; break;
                case Gesture.Cards:
                    int n = IslandStack.Shown().Count;
                    double pos = gestureFrom - gy / StackPitch;
                    double home = Math.Round(gestureFrom); // one card per swipe
                    pos = Math.Max(home - 1, Math.Min(home + 1, pos));
                    stackDragging = true; StackTrack(pos, n); break; // StepStack keeps the frames coming
                case Gesture.Tabs:
                    double tabHome = Math.Round(gestureFrom), page = gestureFrom - gx / TabPage; // one tab per swipe
                    TabTrack(Math.Max(tabHome - 1, Math.Min(tabHome + 1, page))); break; // StepTabs keeps the frames coming
                case Gesture.Notif: gestureX.Snap(gx); held = true; break;
                case Gesture.Pill:
                    float pull = mode == Mode.Panel ? (gy > 0 ? Rubber(gy, 40) : gy) : gy < 0 ? gy : Rubber(gy, 120);
                    springH.Value = Math.Max(IdleH, gestureH + pull); springH.Velocity = 0;
                    springW.Value = Math.Max(IdleW, gestureW + pull * 0.35); springW.Velocity = 0;
                    held = true; break;
                case Gesture.List:
                    if (gy != listAt) { ListWheel((listAt - gy) / (30 * Ds)); listAt = gy; }
                    held = true; break;
                case Gesture.Rows: held = true; break;
            }

            bool busy = held;
            if (gesture != Gesture.Tabs && gesture != Gesture.Notif)
            {
                double to = notifOut ? Math.Sign(gestureX.Value) * targetW : 0;
                if (notifOut && Math.Abs(gestureX.Value) >= targetW * 0.9) DismissPopup();
                else if (!gestureX.IsSettled(to, 0.3)) { gestureX.Step(to, 24, 1.0, dt); busy = true; }
                else gestureX.Snap(to);
                if (mode == Mode.Idle && !notifOut) gestureX.Snap(0);
            }
            if (gesture != Gesture.Skip)
            {
                if (!nudgeX.IsSettled(0, 0.3)) { nudgeX.Step(0, 22, 1.0, dt); busy = true; }
                else nudgeX.Snap(0);
            }
            return busy;
        }

        // Fingers lifted: commit if dragged far enough or flicked, otherwise the springs take it back.
        void EndGestureRow()
        {
            Gesture ended = gesture;
            gesture = Gesture.None;
            float travel = gestureVertical ? gy : gx;
            bool flick = Math.Abs(gestureV) > 500 && Math.Sign(gestureV) == Math.Sign(travel) && Math.Abs(travel) > 16;
            switch (ended)
            {
                case Gesture.Scrub:
                    scrubbing = gestureScrub = false;
                    MediaTimeline t = MediaFeed.Timeline;
                    if (t != null) MediaFeed.Seek(scrubAt * t.Duration);
                    dragDirty = true;
                    break;
                case Gesture.Skip:
                    if (Math.Abs(travel) > 70 || flick) { if (travel < 0) MediaFeed.Next(); else MediaFeed.Previous(); }
                    break;
                case Gesture.Cards:
                    stackDragging = false;
                    tailT = gestureT; tailSign = lastDeltaSign;
                    int started = stackAt;
                    StackRelease(gestureFrom, -gestureV / StackPitch);
                    // One short step (a high-resolution wheel notch) still turns a card instead of springing back.
                    if (stackAt == started && Math.Abs(gy) >= 8) StackGo(gy < 0 ? 1 : -1);
                    break;
                case Gesture.Tabs:
                    TabRelease(gestureFrom, -gestureV / TabPage);
                    break;
                case Gesture.Notif:
                    notifOut = Math.Abs(travel) > targetW * 0.3 || flick;
                    break;
                case Gesture.Pill:
                    bool commit = Math.Abs(travel) > 40 || flick;
                    if (!commit) break;
                    if (travel > 0 && mode != Mode.Panel) { mode = Mode.Panel; Feed.Unread = 0; gestureShut = false; lastHover = DateTime.Now.AddSeconds(1); }
                    else if (travel < 0 && mode != Mode.Idle)
                    {
                        if (mode == Mode.Notif && current != null) Feed.Remove(current);
                        mode = Mode.Idle;
                        gestureShut = true; // stays shut until the pointer leaves
                    }
                    break;
            }
            if (ended == Gesture.Cards || ended == Gesture.Tabs) StartFrames(); else Wake();
        }

        void DismissPopup()
        {
            notifOut = false;
            gestureX.Snap(0);
            if (mode == Mode.Notif && current != null) Feed.Remove(current);
            if (mode == Mode.Notif || mode == Mode.Toast) { mode = Mode.Idle; gestureShut = true; }
            Wake();
        }

        // Tabs in the order DrawTabs shows them (IslandTabConfig.cs).
        int TabCount { get { return BarTabs().Count; } }

        int GestureTab() { return Math.Max(0, BarTabs().IndexOf(CurrentTab)); }

        void SelectTab(int i)
        {
            List<string> l = BarTabs();
            SelectKey(l[Math.Max(0, Math.Min(l.Count - 1, i))]);
        }
    }

    sealed partial class SettingsForm
    {
        void IslandGestureSettings(SetCard c)
        {
            Toggle(c, "Touchpad gestures", SetCfg.GetBool("island-gestures", true), v => SetCfg.SetBool("island-gestures", v));
            string cur = SetCfg.Get("island-gesture-natural");
            PickerRow(c, "Natural direction", new[] { "Follow Windows", "On", "Off" }, cur == null ? 0 : cur == "on" ? 1 : 2,
                i => { SetCfg.Set("island-gesture-natural", i == 0 ? null : i == 1 ? "on" : "off", false); return true; }, "Couldn't save");
        }
    }
}
