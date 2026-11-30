// Settings page "Screenshots & Recording": where screenshots and screen recordings are saved.

using System;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class SettingsForm
    {
        void CapturePage()
        {
            Head("Screenshots");
            SetCard c = NewCard();
            FolderRows(c, "screenshots", ShotFolder.Current, ShotFolder.Default, ShotFolder.Choose, ShotFolder.Reset, ShotFolder.Open);
            Note("Used by the island, both screenshot widgets, the menu bar and Control Center. If the folder can't be written to, the shot is saved in %LOCALAPPDATA%\\MacDock\\Screenshots and you are told.");

            Head("Screen recording");
            c = NewCard();
            FolderRows(c, "recordings", RecordFolder.Current, RecordFolder.Default, RecordFolder.Choose, RecordFolder.Reset, RecordFolder.Open);
            Note("If the folder can't be written to, the recording is saved in %LOCALAPPDATA%\\MacDock\\Recordings.");
            RecordingRows();

            Head("Auto delete");
            c = NewCard();
            Link(c, "Delete old screenshots and recordings", CaptureCleanup.Label, () => { CaptureCleanup.Cycle(); BuildPage(current); });
            Note("Moves MacDock's captures older than this from the two folders above to the Recycle Bin, a minute after you change it, at startup and every hour. Other files are never touched.");
        }

        void RecordingRows()
        {
            SetCard c = NewCard();
            Toggle(c, "Record system audio", RecCfg.System, v => RecCfg.System = v);
            Toggle(c, "Record microphone", RecCfg.Mic, v => RecCfg.Mic = v);
            var mics = RecMixer.Microphones();
            int at = mics.FindIndex(m => m.Key == RecCfg.MicId);
            Link(c, "Microphone", at < 0 ? "System default" : mics[at].Value, () =>
            {
                RecCfg.MicId = at + 1 < mics.Count ? mics[at + 1].Key : null;
                BuildPage(current);
            });
            Toggle(c, "Show mouse pointer", RecCfg.Cursor, v => RecCfg.Cursor = v);
            Toggle(c, "Show mouse clicks", RecCfg.Clicks, v => RecCfg.Clicks = v);
            c = NewCard();
            CycleRow(c, "Countdown before recording", "rec-timer", new[] { 0, 5, 10 }, 0, " s");
            string[] q = { "Low", "Medium", "High" };
            Link(c, "Video quality", q[RecCfg.Quality], () => { RecCfg.Quality = (RecCfg.Quality + 1) % 3; BuildPage(current); });
            CycleRow(c, "Frame rate (up to)", "rec-fps", new[] { 60, 30 }, 60, " fps");
            c = NewCard();
            Toggle(c, "Show floating thumbnail", RecCfg.Thumb, v => RecCfg.Thumb = v);
            Toggle(c, "Copy recording to clipboard", RecCfg.Clipboard, v => RecCfg.Clipboard = v);
            Toggle(c, "Remember last selection", RecCfg.Remember, v => RecCfg.Remember = v);
            Toggle(c, "Shortcut Ctrl+Alt+Shift+R", RecCfg.Hotkey, v => RecCfg.Hotkey = v);
            Link(c, "Open recording toolbar", null, ScreenCapture.ToggleRecord);
            Note("Window recordings don't show click rings. Pause and Stop are in the menu bar and the Dynamic Island.");
        }

        void FolderRows(SetCard c, string what, string folder, string standard, Func<string, string> choose, Action reset, Action open)
        {
            Info(c, "Save to", folder);
            Link(c, "Choose " + what + " folder...", null, () =>
            {
                using (var d = new FolderBrowserDialog { Description = "Choose where MacDock saves " + what + " (any drive)", ShowNewFolderButton = true })
                {
                    if (System.IO.Directory.Exists(folder)) d.SelectedPath = folder;
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    string why = choose(d.SelectedPath);
                    if (why != null) MessageBox.Show(this, "MacDock can't save " + what + " there:\n\n" + why + "\n\nThe previous folder is unchanged.", "MacDock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    else BeginInvoke((Action)(() => BuildPage(current)));
                }
            });
            Link(c, "Open " + what + " folder", null, open);
            Link(c, "Reset " + what + " folder to default", standard, () => { reset(); BeginInvoke((Action)(() => BuildPage(current))); });
        }

        // Pointer left on the pages that used to hold the folder setting.
        void CaptureLink()
        {
            Head("Screenshots");
            SetCard c = NewCard();
            Link(c, "Screenshot and recording folders", null, () => BeginInvoke((Action)(() => GoTo("capture", true))));
        }
    }
}
