// Settings > Dynamic Island: toggles and choices for the island hub features.

using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class SettingsForm
    {
        void PinnedAppSettings()
        {
            Head("Pinned apps");
            SetCard c = NewCard();
            HubToggle(c, "Pinned apps and recent files", "island-launcher", true);
            List<string> pins = LaunchData.PinPaths();
            foreach (string path in pins)
            {
                string p = path;
                Link(c, Path.GetFileNameWithoutExtension(p), "Remove", () => { pins.Remove(p); SetCfg.Set("island-pins", string.Join("|", pins.ToArray()), false); BuildPage(current); });
            }
            if (pins.Count < LaunchData.MaxPins)
                Link(c, "Add app...", null, () =>
                {
                    string p = PickApp();
                    if (p == null) return;
                    pins.Add(p); SetCfg.Set("island-pins", string.Join("|", pins.ToArray()), false); BuildPage(current);
                });
            Link(c, "Use the Dock's apps", null, () => { SetCfg.Set("island-pins", null, false); BuildPage(current); });

        }

        void AppStyleSettings()
        {
            Head("App styles");
            SetCard c = NewCard();
            HubToggle(c, "Glow for chosen apps", "island-styles", true);
            List<KeyValuePair<string, string>> styles = AppStyles.List();
            for (int i = 0; i < styles.Count; i++)
            {
                int n = i;
                int colour = Math.Max(0, Array.IndexOf(AppStyles.Colors, styles[n].Value));
                Link(c, styles[n].Key, AppStyles.Names[colour], () =>
                {
                    int next = (colour + 1) % (AppStyles.Colors.Length + 1); // past the last colour removes the app
                    if (next == AppStyles.Colors.Length) styles.RemoveAt(n);
                    else styles[n] = new KeyValuePair<string, string>(styles[n].Key, AppStyles.Colors[next]);
                    AppStyles.Save(styles); BuildPage(current);
                });
            }
            Link(c, "Add app...", null, () =>
            {
                string p = PickApp();
                if (p == null) return;
                styles.Add(new KeyValuePair<string, string>(Path.GetFileNameWithoutExtension(p), AppStyles.Colors[1]));
                AppStyles.Save(styles); BuildPage(current);
            });
            Note("The island glows in the app's colour while it plays media or is the active window. Click an app to step through colours; the step after the last colour removes it.");
        }

        void HubToggle(SetCard c, string label, string key, bool def)
        {
            Toggle(c, label, SetCfg.GetBool(key, def), v => SetCfg.SetBool(key, v));
        }

        string PickApp()
        {
            using (var od = new OpenFileDialog { Title = "Choose an app", Filter = "Apps and shortcuts (*.exe;*.lnk)|*.exe;*.lnk", DereferenceLinks = false })
                return od.ShowDialog(this) == DialogResult.OK ? od.FileName : null;
        }
    }
}
