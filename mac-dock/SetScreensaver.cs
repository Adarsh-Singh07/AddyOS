// Settings page "Screensaver".

using System;
using System.IO;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class SettingsForm
    {
        void ScreensaverPage()
        {
            Head("Screensaver");
            SetCard c = NewCard();
            Toggle(c, "Screensaver", Saver.Enabled, v => SetCfg.SetBool("screensaver", v));
            CycleRow(c, "Start after being idle for", "screensaver-delay", new[] { 1, 2, 3, 5, 10, 15, 20, 30, 60 }, 5, " min");
            PickerRow(c, "Style", Saver.StyleNames, Array.IndexOf(Saver.Styles, Saver.Style),
                i => { SetCfg.Set("screensaver-style", Saver.Styles[i], false); return true; }, "Couldn't save");
            Toggle(c, "Show on every display", Saver.AllScreens, v => SetCfg.SetBool("screensaver-all-screens", v));
            Link(c, "Preview", null, Saver.Preview);
            Note("Press any key, click or move the pointer to leave. It waits while a video, call, presentation, screen recording or Keep Awake is active. With \"Show on every display\" off, other displays turn black.");

            Head("StandBy");
            c = NewCard();
            Toggle(c, "StandBy after being idle", Saver.StandBy, v => SetCfg.SetBool("screensaver-standby", v));
            PickerRow(c, "Clock face", StandByState.FaceNames, Math.Max(0, Array.IndexOf(StandByState.Faces, Saver.StandByFace)),
                i => { SetCfg.Set("standby-face", StandByState.Faces[i], false); return true; }, "Couldn't save");
            PickerRow(c, "Clock colour", StandByState.ColourNames, Math.Max(0, Array.IndexOf(StandByState.Colours, Saver.StandByColour)),
                i => { SetCfg.Set("standby-colour", StandByState.Colours[i], false); return true; }, "Couldn't save");
            string[] night = { "off", "auto", "on" };
            PickerRow(c, "Red night mode", new[] { "Off", "10 PM to 6 AM", "Always" }, Math.Max(0, Array.IndexOf(night, Saver.StandByNight)),
                i => { SetCfg.Set("standby-night", night[i], false); return true; }, "Couldn't save");
            Toggle(c, "Weather panel", Saver.StandByWeather, v => SetCfg.SetBool("standby-weather", v));
            Link(c, "Preview StandBy", null, Saver.PreviewStandBy);

            Head("StandBy pages");
            c = NewCard();
            StandBySwitch(c, "Widget stacks", "standby-page-widgets");
            StandBySwitch(c, "Calendar", "standby-page-calendar");
            StandBySwitch(c, "Now Playing", "standby-page-music");
            StandBySwitch(c, "Photos", "standby-page-photos");
            c = NewCard();
            Toggle(c, "Smart Rotate stacks", SetCfg.GetBool("standby-rotate", false), v => SetCfg.SetBool("standby-rotate", v));
            StandBySwitch(c, "Widget Suggestions", "standby-suggest");
            Link(c, "Restore removed widgets", null, () => { SetCfg.Set("standby-stack-left", null, false); SetCfg.Set("standby-stack-right", null, false); SetStatus("Widget stacks restored"); });

            Head("StandBy extras");
            c = NewCard();
            StandBySwitch(c, "Animations (rolling digits, page slides, jiggle)", "standby-animations");
            StandBySwitch(c, "Sweeping second hand", "standby-sweep");
            StandBySwitch(c, "Next alarm line", "standby-alarm");
            StandBySwitch(c, "Battery ring", "standby-battery");
            StandBySwitch(c, "Charging ring when plugged in", "standby-charging");
            StandBySwitch(c, "Photo captions (time, date, folder)", "standby-captions");
            Note("Hold on a widget stack to edit it. The alarm line shows the next alarm of MacDock's Alarms widget. Photos come from the folder below, or your Pictures folder if none is chosen.");
            Note("Replaces the style above while on. Panels: clock, calendar, weather, now playing and your photos. Drag sideways, Shift + wheel, a sideways wheel or the arrow keys change pages. On the clock, click, scroll or drag up or down for another face (on a widget stack, for another widget); C changes the colour, N night mode; Esc or a right click leaves. Weather uses MacDock's weather and internet settings.");

            Head("Photos");
            c = NewCard();
            Info(c, "Folder", Saver.PhotoFolder ?? "Not chosen");
            Link(c, "Choose photo folder...", null, () => PickSaverFolder("screensaver-photos", Saver.PhotoFolder, "Choose the folder of photos to show"));

            Head("My video");
            c = NewCard();
            Info(c, "Source", Saver.VideoPath ?? "Not chosen");
            Link(c, "Choose a video file...", null, () =>
            {
                using (var d = new OpenFileDialog { Title = "Choose a video for the screensaver", Filter = "Videos|*.mp4;*.mov;*.m4v;*.wmv;*.mkv;*.avi;*.webm|All files|*.*" })
                    if (d.ShowDialog(this) == DialogResult.OK) { SetCfg.Set("screensaver-video", d.FileName, false); BeginInvoke((Action)(() => BuildPage(current))); }
            });
            Link(c, "Choose a video folder...", null, () => PickSaverFolder("screensaver-video", Saver.VideoPath, "Choose a folder of videos; they play in turn"));
            Note("Your own files, such as videos you downloaded. They play muted. MacDock includes none and downloads nothing.");
        }

        void StandBySwitch(SetCard c, string label, string key)
        {
            Toggle(c, label, SetCfg.GetBool(key, true), v => SetCfg.SetBool(key, v));
        }

        void PickSaverFolder(string key, string now, string title)
        {
            using (var d = new FolderBrowserDialog { Description = title, ShowNewFolderButton = false })
            {
                if (now != null && Directory.Exists(now)) d.SelectedPath = now;
                if (d.ShowDialog(this) != DialogResult.OK) return;
                SetCfg.Set(key, d.SelectedPath, false);
                BeginInvoke((Action)(() => BuildPage(current)));
            }
        }
    }
}
