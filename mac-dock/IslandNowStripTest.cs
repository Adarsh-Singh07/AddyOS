// Test ("strip" in scratch\island.trigger): opens the island, saves a picture, checks the media card is not also in a
// row, taps the strip open and back through the island's own mouse handlers. No input is sent; no media button is used.

using System;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class IslandForm
    {
        System.Windows.Forms.Timer stripTimer;
        int stripStep;
        string stripReport;

        void StartStripTest()
        {
            if (stripTimer != null && stripTimer.Enabled) return;
            stripStep = 0; stripReport = "";
            IslandSheet.TestMode = true;
            if (stripTimer == null) { stripTimer = new System.Windows.Forms.Timer { Interval = 900 }; stripTimer.Tick += (s, e) => StripTestTick(); }
            SelectTab(0); mode = Mode.Panel; lastHover = DateTime.Now.AddSeconds(30); Wake();
            stripTimer.Start();
        }

        void StripTestTick()
        {
            try
            {
                int step = stripStep++;
                if (!IslandSheet.IsOpen) { mode = Mode.Panel; lastHover = DateTime.Now.AddSeconds(30); }
                if (step == 0) { Wake(); return; }
                if (step == 1)
                {
                    bool inRow = false;
                    for (int r = 0; r < IslandStackRows.Count; r++) if (OnRow(r, () => IslandStack.Shown().Exists(c => c.Id == "media"))) inRow = true;
                    stripReport = "switch " + (NowStripOn ? "on" : "off") + ", playing session " + (Feed.Media != null ? "yes" : "no") + ", strip height " + NowStripHeight + ", panel " + PanelHeight() + ", media also in a row " + inRow;
                    DemoShot("strip");
                    return;
                }
                if (step == 2)
                {
                    if (!NowStripShown) { StripTestEnd(); return; }
                    expandHit = null;
                    foreach (Hit h in hits) if (h.Expands == "media") expandHit = h;
                    int buttons = 0;
                    if (expandHit != null) foreach (Hit h in hits) if (h != expandHit && expandHit.Rect.Contains(h.Rect.Location)) buttons++;
                    stripReport += "; buttons on strip " + buttons + "; tap=" + (TestTap() && IslandSheet.IsOpen ? "ok" : "FAIL");
                    return;
                }
                if (step == 3) { if (IslandSheet.IsOpen) IslandSheet.TestBack(); return; }
                if (step < 6) return;
                stripReport += "; back=" + (!IslandSheet.IsOpen && mode == Mode.Panel ? "ok" : "FAIL") + ", front card " + stackId;
                StripTestEnd();
            }
            catch (Exception ex) { stripReport += "; error " + ex.Message; StripTestEnd(); }
        }

        void StripTestEnd()
        {
            stripTimer.Stop();
            IslandSheet.TestMode = false;
            Program.Log("Island strip test: " + stripReport);
            mode = Mode.Idle; lastHover = DateTime.MinValue; Wake();
        }
    }
}
