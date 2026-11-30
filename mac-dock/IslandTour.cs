// Test tour (scratch\island.trigger containing "tour" or "tour100"): opens the island without any input, shows every
// stack card and every tab at rest, saves each as scratch\island-*.png, then closes and saves frames of the close.

using System;

namespace MacDock
{
    sealed partial class IslandForm
    {
        int tourStep = -1, tourClose;
        double tourAt;

        void StartTour(double now)
        {
            tourStep = 0; tourAt = now; tourClose = 0; demo = true;
            SelectTab(0); mode = Mode.Panel; lastHover = DateTime.Now.AddSeconds(30);
            Wake();
        }

        void TourTick(double now)
        {
            double t = now - tourAt;
            int cards = IslandStack.Shown().Count, tabs = TabCount;
            if (tourStep >= cards + tabs) // closing
            {
                if (tourClose == 0 && t > 0.05) { DemoShot("close1"); tourClose = 1; }
                else if (tourClose == 1 && t > 0.14) { DemoShot("close2"); tourClose = 2; }
                else if (tourClose == 2 && t > 1.5) { DemoShot("idle"); tourStep = -1; demo = false; demoDs = 0; HubCfg.DemoLauncher = false; Wake(); return; }
                StartFrames();
                return;
            }
            lastHover = DateTime.Now.AddSeconds(2);
            if (mode != Mode.Panel) { tourStep = -1; demo = false; demoDs = 0; HubCfg.DemoLauncher = false; return; }
            if (t < 1.3) { StartFrames(); return; }
            DemoShot(tourStep < cards ? "card-" + IslandStack.Shown()[tourStep].Id : "tab-" + IslandTabCfg.Name(BarTabs()[tourStep - cards]) + (HubCfg.DemoLauncher ? "-list" : ""));
            if (tourStep == cards + tabs - 1 && !HubCfg.DemoLauncher && !SetCfg.GetBool("island-launcher", true))
            {
                HubCfg.DemoLauncher = true; tourAt = now + 5; Wake(); return; // once more with the apps list, after it has been read
            }
            tourStep++; tourAt = now;
            if (tourStep < cards) { stackId = IslandStack.Shown()[tourStep].Id; stackPos.Snap(tourStep); stackAtId = stackId; stackAt = tourStep; }
            else if (tourStep < cards + tabs) SelectTab(tourStep - cards);
            else { mode = Mode.Idle; gestureShut = true; } // stays shut even if the pointer happens to be there
            if (tourStep >= cards + tabs) lastHover = DateTime.MinValue;
            Wake();
        }
    }
}
