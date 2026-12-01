// Wheel over a Smart Stack row. Wheel messages are routed by their own screen point, so each row answers to the
// pointer above it. Sideways wheels and Shift+wheel flip cards too; an ordinary notch goes through OnMouseWheel and
// small (high-resolution or touchpad) steps through the gesture code. Also the "wheel" test hook.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class IslandForm
    {
        Point wheelAt;          // where the latest wheel message points, in drawing coordinates
        double cardWheelT;
        double stackScrollT = -10; // last wheel event that scrolled a row
        const double StackScrollHold = 0.6;

        // A scroll that is moving cards keeps doing so when a level slider slides in under the pointer.
        bool StackScrolling(Point at)
        {
            return mode == Mode.Panel && IslandTime.Now - stackScrollT < StackScrollHold && OnRow(RowAt(at), () => stackRect.Contains(at));
        }

        // Called for every wheel message first. True: it was a sideways or Shift notch over a row, and a card flipped.
        bool CardWheel(ref Message m)
        {
            long w = m.WParam.ToInt64(), l = m.LParam.ToInt64();
            wheelAt = PointToClient(new Point((short)(l & 0xFFFF), (short)((l >> 16) & 0xFFFF)));
            int delta = (short)((w >> 16) & 0xFFFF);
            bool sideways = m.Msg == 0x020E, shift = !sideways && (w & 0x0004) != 0;
            // sideways touchpad swipes (small steps) keep switching tabs
            if (!(shift || sideways && Math.Abs(delta) >= 120) || delta == 0) return false;
            // a big step in the middle of a touchpad swipe belongs to that swipe, not to a tilt wheel
            if (sideways && gesture != Gesture.None && IslandTime.Now - gestureT <= GestureQuiet) return false;
            if (mode != Mode.Panel || editing || !HomeTab || !IslandStack.On) return false;
            int row = RowAt(wheelAt);
            if (!OnRow(row, () => stackRect.Contains(wheelAt))) return false;
            lastHover = DateTime.Now;
            double now = stackScrollT = IslandTime.Now;
            if (now - cardWheelT >= 0.12)
            {
                cardWheelT = now;
                int dir = (sideways ? delta > 0 : delta < 0) ? 1 : -1; // right or down: the next card
                OnRow(row, () => { StackGo(dir); return true; });
            }
            return true;
        }

        // ---------- test: "wheel" in scratch\island.trigger ----------
        // Sends wheel messages to the island's own window, pointed at each row, and logs which card each one lands on.

        [DllImport("user32.dll", EntryPoint = "SendMessageW")] static extern IntPtr SendWheel(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        System.Windows.Forms.Timer wheelTimer;
        int wheelStep, wheelRowTested, wheelIndex;
        string wheelReport;
        string[] wheelFronts;

        void StartWheelTest()
        {
            if (wheelTimer != null && wheelTimer.Enabled) return;
            wheelStep = wheelRowTested = 0; wheelReport = "";
            if (wheelTimer == null) { wheelTimer = new System.Windows.Forms.Timer { Interval = 900 }; wheelTimer.Tick += (s, e) => WheelTestTick(); }
            SelectTab(0); mode = Mode.Panel; lastHover = DateTime.Now.AddSeconds(30); Wake();
            wheelTimer.Start();
        }

        void WheelTestTick()
        {
            try
            {
                mode = Mode.Panel; lastHover = DateTime.Now.AddSeconds(30);
                int step = wheelStep++;
                if (step == 0) { Wake(); return; }
                // message, delta per event, events, keys, cards expected to move
                int[][] cases =
                {
                    new[] { 0x020A, -120, 1, 0, 1 }, new[] { 0x020A, 120, 1, 0, -1 }, new[] { 0x020A, -30, 4, 0, 1 }, new[] { 0x020A, 40, 1, 0, -1 },
                    new[] { 0x020E, 120, 1, 0, 1 }, new[] { 0x020A, 120, 1, 4, -1 },
                };
                string[] names = { "notch down", "notch up", "4 small down", "1 small up", "sideways", "shift up" };
                int n = IslandStackRows.Count, k = step - 1;
                if (k > 0)
                {
                    // the result of the case sent on the last tick
                    int[] done = cases[(k - 1) % cases.Length];
                    int row = (k - 1) / cases.Length;
                    List<IIslandCard> list = OnRow(row, () => IslandStack.Shown());
                    int now = list.FindIndex(c => c.Id == Front(row)), want = Math.Max(0, Math.Min(list.Count - 1, wheelIndex + done[4]));
                    bool others = true;
                    for (int i = 0; i < n; i++) if (i != row && Front(i) != wheelFronts[i]) others = false;
                    wheelReport += ((k - 1) % cases.Length == 0 ? "; row " + (row + 1) + ":" : ",") + " " + names[(k - 1) % cases.Length] + "=" + (now == want && others ? "ok" : "FAIL(" + wheelIndex + "->" + now + (others ? "" : ", another row moved") + " " + wheelFronts[row] + ">" + Front(row) + " in " + string.Join("|", list.ConvertAll(c => c.Id).ToArray()) + ")");
                }
                if (k >= n * cases.Length)
                {
                    wheelTimer.Stop();
                    Program.Log("Island wheel test: " + n + " rows" + wheelReport);
                    mode = Mode.Idle; lastHover = DateTime.MinValue; Wake();
                    return;
                }
                int r = k / cases.Length;
                int[] send = cases[k % cases.Length];
                List<IIslandCard> cardsNow = OnRow(r, () => IslandStack.Shown());
                if (k % cases.Length == 0 && cardsNow.Count > 2) { OnRow(r, () => { stackId = cardsNow[1].Id; stackPos.Snap(1); return true; }); Wake(); Redraw(); }
                wheelIndex = cardsNow.FindIndex(c => c.Id == Front(r));
                wheelFronts = new string[n];
                for (int i = 0; i < n; i++) wheelFronts[i] = Front(i);
                Rectangle rect = OnRow(r, () => stackRect);
                float us = IslandCfg.Scale;
                Point screen = base.PointToScreen(new Point((int)((rect.Left + rect.Width / 3) * us), (int)((rect.Top + rect.Height / 2) * us)));
                for (int i = 0; i < send[2]; i++)
                    SendWheel(Handle, send[0], (IntPtr)(((long)(send[1] & 0xFFFF) << 16) | (uint)send[3]), (IntPtr)((screen.Y << 16) | (screen.X & 0xFFFF)));
            }
            catch (Exception ex) { wheelTimer.Stop(); Program.Log("Island wheel test: error " + ex.Message + wheelReport); }
        }
    }
}
