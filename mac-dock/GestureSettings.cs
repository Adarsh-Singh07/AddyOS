// Settings > Touchpad Gestures. MacDock only reads Windows' touchpad settings; it never changes them.

using System;
using System.Collections.Generic;

namespace MacDock
{
    sealed partial class SettingsForm
    {
        // Windows' own multi-finger gestures that are switched on and would react at the same time.
        static string WindowsGestureConflicts()
        {
            var on = new List<string>();
            foreach (string[] g in new[] { new[] { "ThreeFingerSlideEnabled", "three-finger swipes" }, new[] { "FourFingerSlideEnabled", "four-finger swipes" } })
            {
                try
                {
                    object v = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\PrecisionTouchPad", g[0], null);
                    if (v == null || (v is int && (int)v != 0)) on.Add(g[1]);
                }
                catch { }
            }
            return string.Join(" and ", on);
        }

        void TouchpadGesturesPage()
        {
            bool pad = TouchpadReader.Present();
            Head("Touchpad gestures");
            var c = NewCard();
            Toggle(c, "macOS-style gestures", GestureActions.Enabled, v => SetCfg.SetBool("mac-gestures", v));
            Note(pad ? "Precision touchpad found. Changes apply at once."
                     : "No precision touchpad found, so gestures will not work here.");

            Head("Gestures");
            c = NewCard();
            Switch(c, "Swipe up with 3 or 4 fingers: Mission Control", "up");
            Switch(c, "Swipe down with 3 or 4 fingers: App Expose", "down");
            Switch(c, "Swipe left or right with the other finger count: switch desktops", "sides");
            Switch(c, "Natural direction between desktops", "natural");
            Switch(c, "Pinch with thumb and 3 fingers: Launchpad", "pinch");
            Switch(c, "Spread thumb and 3 fingers: show desktop", "spread");
            Switch(c, "Two fingers in from the right edge", "edge");
            PickerRow(c, "The right edge opens", new[] { "Notifications", "Control Center" }, SetCfg.Get("gesture-edge-opens") == "control" ? 1 : 0,
                i => { SetCfg.Set("gesture-edge-opens", i == 1 ? "control" : "notifications", false); return true; }, "Couldn't save");

            Head("Swipe between apps");
            c = NewCard();
            Switch(c, "Swipe left or right to move between apps", "apps");
            Choice(c, "Fingers", "gesture-apps-fingers", new[] { "3", "4", "3 or 4" }, new[] { "three", "four", "both" }, 1);
            Switch(c, "Natural direction (apps follow your fingers)", "apps-natural");
            Switch(c, "Start again past the last app", "apps-wrap");
            Note("Apps slide with your fingers, as on macOS.");

            Head("Three-finger drag");
            c = NewCard();
            Toggle(c, "Three-finger drag (move windows, select text)", SetCfg.GetBool("gesture-drag", false), v => SetCfg.SetBool("gesture-drag", v));
            Choice(c, "Pointer speed while dragging", "gesture-drag-speed", new[] { "Slow", "Normal", "Fast", "Faster" }, new[] { "slow", "normal", "fast", "faster" }, 1);
            Choice(c, "Keep dragging after lifting", "gesture-drag-hold", new[] { "Off", "0.3 s", "0.6 s", "1 s" }, new[] { "off", "short", "medium", "long" }, 1);
            Choice(c, "Movement before a drag starts", "gesture-drag-start", new[] { "Short", "Normal", "Long" }, new[] { "short", "normal", "long" }, 1);
            Note("With three-finger drag on, swipes need four fingers.");

            Head("Feel");
            c = NewCard();
            string s = SetCfg.Get("gesture-sensitivity");
            PickerRow(c, "Sensitivity", new[] { "Low", "Medium", "High" }, s == "low" ? 0 : s == "high" ? 2 : 1,
                i => { SetCfg.Set("gesture-sensitivity", i == 0 ? "low" : i == 2 ? "high" : "medium", false); return true; }, "Couldn't save");

            Head("Windows gestures");
            c = NewCard();
            Link(c, "Open Windows touchpad settings", null, () => { try { System.Diagnostics.Process.Start("ms-settings:devices-touchpad"); } catch (Exception ex) { Program.Log(ex); } });
            string clash = WindowsGestureConflicts();
            Note(clash.Length == 0 ? "Only MacDock reacts to three- and four-finger swipes."
                : "Windows also reacts to " + clash + ". Set these to Nothing there.");
        }

        void Choice(SetCard c, string label, string key, string[] names, string[] values, int fallback)
        {
            int at = Array.IndexOf(values, SetCfg.Get(key));
            PickerRow(c, label, names, at < 0 ? fallback : at, i => { SetCfg.Set(key, values[i], false); return true; }, "Couldn't save");
        }

        void Switch(SetCard c, string label, string key)
        {
            Toggle(c, label, SetCfg.GetBool("gesture-" + key, true), v => SetCfg.SetBool("gesture-" + key, v));
        }
    }
}
