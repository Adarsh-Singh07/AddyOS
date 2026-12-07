// Addy assistant engine hanger & comprehensive Settings UI (Gemini Live + Wake Word + .md Persona/Memory).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace AddyOS
{
    interface IAddyProvider
    {
        string Name { get; }
        bool Ready { get; }
        string Ask(string question, List<AddyTurn> earlier, Action<string> partial, Func<bool> stopped);
        void Stop();
    }

    static class AddyEngine
    {
        static readonly object gate = new object();
        static IAddyProvider provider;

        public static void Register(IAddyProvider p)
        {
            lock (gate) { provider = p; }
        }

        public static string ProviderName
        {
            get { lock (gate) { return provider != null ? provider.Name : AddyLive.ModelName; } }
        }

        public static bool Ready
        {
            get { lock (gate) { return provider != null && provider.Ready; } }
        }

        public static string Ask(string question, List<AddyTurn> earlier, Action<string> partial, Func<bool> stopped)
        {
            IAddyProvider p;
            lock (gate) { p = provider; }
            if (p == null || !p.Ready) return IslandForm.AddyNoProvider;
            return p.Ask(question, earlier, partial, stopped);
        }

        public static void Stop()
        {
            IAddyProvider p;
            lock (gate) { p = provider; }
            if (p != null) p.Stop();
            AddyLive.StopSession(true);
        }
    }

    sealed partial class SettingsForm
    {
        void AddySettings()
        {
            string assistantName = AddyMemory.AssistantName;
            string wakePhrase = AddyMemory.WakePhrase;
            Head("Addy Assistant");
            SetCard c = NewCard();
            Field(c, "Assistant name", assistantName, "Wake word: \"" + wakePhrase + "\" \u00b7 Press Enter or leave field to apply", false, v =>
            {
                AddyMemory.AssistantName = v;
                AddyWake.Refresh(true);
                BeginInvoke((Action)(() =>
                {
                    if (DockForm.Instance != null) DockForm.Instance.RefreshWidgets();
                    if (current == "island-addy") BuildPage("island-addy");
                }));
            });
            Toggle(c, "Enable " + assistantName, SetCfg.GetBool("island-addy", true), v =>
            {
                SetCfg.SetBool("island-addy", v);
                AddyWake.Refresh(true);
                if (DockForm.Instance != null) DockForm.Instance.RefreshWidgets();
            });
            Toggle(c, "Show " + assistantName + " Orb in Menu Bar", SetCfg.GetBool("menubar-addy", true), v => SetCfg.SetBool("menubar-addy", v));
            Toggle(c, "Show " + assistantName + " Orb in Dock", SetCfg.GetBool("dock-addy", true), v =>
            {
                SetCfg.SetBool("dock-addy", v);
                if (DockForm.Instance != null) DockForm.Instance.RefreshWidgets();
            });
            Note(assistantName + " uses Gemini Live for real-time voice conversations and local Windows control.");

            Head("Wake Word & Voice Mode");
            SetCard wake = NewCard();
            Toggle(wake, "\"" + wakePhrase + "\" & greetings wake word (zero-cost local)", AddyWake.Enabled, v => { AddyWake.Enabled = v; BuildPage("island-addy"); });
            Toggle(wake, "Mute wake listener", AddyWake.Muted, v => { AddyWake.Muted = v; BuildPage("island-addy"); });
            Field(wake, "Custom wake greetings", AddyMemory.WakeGreetingsRaw, "Comma-separated prefixes before \"" + assistantName + "\"", false, v =>
            {
                AddyMemory.WakeGreetingsRaw = v;
                AddyWake.Refresh(true);
                BeginInvoke((Action)(() => { if (current == "island-addy") BuildPage("island-addy"); }));
            });
            PickerRow(wake, "Wake sensitivity", AddyWake.SensitivityLabels, AddyWake.SensitivityIndex, i =>
            {
                AddyWake.SensitivityIndex = i;
                AddyWake.Refresh(true);
                return true;
            }, "Could not update wake sensitivity.");
            Info(wake, "Wake listener", AddyWake.StatusText);
            Toggle(wake, "Push-to-Talk (off = continuous conversation)", AddyLive.PushToTalk, v => AddyLive.PushToTalk = v);
            Toggle(wake, "Headset / Full-duplex mode (off = Echo Guard)", AddyLive.HeadsetMode, v => AddyLive.HeadsetMode = v);
            Toggle(wake, "Continue conversations", AddyTalk.On, v => { SetCfg.SetBool("addy-continue", v); if (!v) AddyTalk.Clear(); BuildPage("island-addy"); });
            if (AddyTalk.On)
                Link(wake, "Idle disconnect after", AddyTalk.IdleMinutes + (AddyTalk.IdleMinutes == 1 ? " minute" : " minutes"), () =>
                {
                    int at = Array.IndexOf(AddyTalk.IdleChoices, AddyTalk.IdleMinutes);
                    SetCfg.Set("addy-idle-min", AddyTalk.IdleChoices[(at + 1) % AddyTalk.IdleChoices.Length].ToString(), false);
                    BuildPage("island-addy");
                });
            Note("Gemini Live stays disconnected while waiting locally \u2014 zero API cost when idle.");

            Head("Keyboard shortcut");
            SetCard keys = NewCard();
            HotkeyRow(keys, assistantName, "hotkey-island-addy", IslandForm.DefaultAddyKey);
            string combo = SetCfg.Get("hotkey-island-addy") ?? IslandForm.DefaultAddyKey;
            bool taken = IslandForm.AddyKeyTaken;
            Note(taken ? "\u26A0 " + combo + " is taken by another app. Pick a different one." : "Press " + combo + " to open " + assistantName + ", and again to close it.");
            var watch = new System.Windows.Forms.Timer { Interval = 700 };
            watch.Tick += (s, e) =>
            {
                if (IsDisposed || current != "island-addy") { watch.Dispose(); return; }
                if (IslandForm.AddyKeyTaken == taken && (SetCfg.Get("hotkey-island-addy") ?? IslandForm.DefaultAddyKey) == combo) return;
                watch.Dispose(); BuildPage("island-addy");
            };
            if (current == "island-addy") watch.Start(); else watch.Dispose();

            Head("Gemini Live API");
            SetCard api = NewCard();
            string[] modelIds = AddyLive.ModelPickerIds();
            string[] modelLabels = AddyLive.ModelPickerLabels();
            SetRow modelRow = null;
            SetRow activeModelRow = null;
            SecretField(api, "Gemini API key", SecretsStore.GeminiApiKey, "Test Connection", (k, cb) => AddyLive.TestConnection(k, (ok, msg) =>
            {
                cb(ok, msg);
                if (ok) OnUi(() =>
                {
                    if (IsDisposed || modelRow == null) return;
                    modelIds = AddyLive.ModelPickerIds();
                    modelLabels = AddyLive.ModelPickerLabels();
                    var pk = modelRow.Widget as SetPicker;
                    if (pk != null)
                    {
                        pk.Options = modelLabels;
                        pk.Index = Math.Max(0, Array.IndexOf(modelIds, AddyLive.ModelSelection));
                    }
                    if (activeModelRow != null) { activeModelRow.Value = AddyLive.ActiveModelName; activeModelRow.Invalidate(); }
                });
            }));
            int mi = Math.Max(0, Array.IndexOf(modelIds, AddyLive.ModelSelection));
            modelRow = PickerRow(api, "Gemini Live model", modelLabels, mi, i =>
            {
                if (i >= 0 && i < modelIds.Length) AddyLive.ModelSelection = modelIds[i];
                OnUi(() => { if (!IsDisposed && activeModelRow != null) { activeModelRow.Value = AddyLive.ActiveModelName; activeModelRow.Invalidate(); } });
                return true;
            }, "Could not change model.");
            Toggle(api, "Extended Thinking (thinkingConfig / low)", AddyLive.ExtendedThinking, v => { AddyLive.ExtendedThinking = v; BuildPage("island-addy"); });
            Toggle(api, "Built-in Google Search grounding (slower turns)", AddyLive.GroundingOn, v => { AddyLive.GroundingOn = v; });
            activeModelRow = Info(api, "Active / selected model", AddyLive.ActiveModelName);
            int vi = Math.Max(0, Array.IndexOf(AddyLive.Voices, AddyLive.VoiceName));
            PickerRow(api, assistantName + " voice", AddyLive.Voices, vi, i => { AddyLive.VoiceName = AddyLive.Voices[i]; return true; }, "Could not change voice.");
            Toggle(api, "\"Yes Boss\" time-aware wake greeting", SetCfg.GetBool("addy-wake-greeting", true), v => SetCfg.SetBool("addy-wake-greeting", v));
            Note("Test Connection queries Google for bidiGenerateContent Live models (e.g. gemini-4-live, gemini-3.8-live, gemini-2.5-flash-native-audio-latest) and caches the list for 24h.");

            Head("Diagnostics & Debug Log");
            SetCard diag = NewCard();
            Info(diag, "Live state", AddyLive.StateLabel());
            Info(diag, "Last turn latency", AddyLive.LastTurnLatencyMs > 0 ? AddyLive.LastTurnLatencyMs + " ms" : "—");
            Info(diag, "Microphone device", AddyLive.MicDeviceName);
            Link(diag, "View Diagnostics & Live Log...", null, () => AddyDiagnosticsForm.ShowViewer(this));
            Note("Inspect live WebSocket status, discovered Live models, mic device, and recent dock.log entries in one click.");

            Head("Persistent Brain & Memory");
            AddyMemory.EnsureInitialized();
            SetCard brainCard = NewCard();
            Info(brainCard, "Brain storage folder", null).Sub = AddyBrainStore.BrainDir;
            Link(brainCard, "Open Brain folder", null, () => { try { System.IO.Directory.CreateDirectory(AddyBrainStore.BrainDir); } catch { } SetUi.OpenTarget(AddyBrainStore.BrainDir); });
            Link(brainCard, "Export Brain Backup (.zip)...", null, () => { if (AddyBrainStore.ExportBackupZip(this)) MacBox.Show(this, "Brain backup exported.", "AddyOS"); });
            Link(brainCard, "Import Brain Backup...", null, () => { if (AddyBrainStore.ImportBackupZip(this)) BuildPage("island-addy"); });
            AddMemoryCard("PERSONA", "Addy Persona (PERSONA.md)", "Reset to default persona");
            AddMemoryCard("USER", "User Profile (USER.md)", "Reset user profile");
            AddMemoryCard("MEMORY", "Long-Term Memory (MEMORY.md)", "Clear memory");
            Note("Stored in %UserProfile%\\Documents\\AddyOS\\Brain\\ (brain.json, reminders.json, .md files) so it survives reinstalls and updates.");
        }

        void AddMemoryCard(string kind, string title, string resetLabel)
        {
            SetCard card = NewCard();
            Info(card, title, null).Sub = AddyMemory.PathOf(kind);
            Link(card, "Open in Editor...", null, () => AddyMemory.OpenInEditor(kind));
            Link(card, "Import .md...", null, () => { if (AddyMemory.ImportFile(this, kind)) BuildPage("island-addy"); });
            Link(card, "Export .md...", null, () => AddyMemory.ExportFile(this, kind));
            Link(card, resetLabel, null, () =>
            {
                if (MacBox.Show(this, resetLabel + " for " + kind + ".md?", "AddyOS", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
                AddyMemory.ResetFile(kind);
                BuildPage("island-addy");
            });
        }
    }

    sealed class AddyDiagnosticsForm : Form
    {
        readonly TextBox box = new TextBox();

        AddyDiagnosticsForm()
        {
            Text = AddyMemory.AssistantName + " Diagnostics & Debug Log";
            Size = new Size(720, 520);
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Color.FromArgb(26, 26, 30);
            ForeColor = Color.White;
            try { Icon = DockForm.LogoIcon(); ShowIcon = true; } catch { }

            box.Multiline = true;
            box.ReadOnly = true;
            box.ScrollBars = ScrollBars.Both;
            box.WordWrap = false;
            box.Font = new Font("Consolas", 9.5f);
            box.BackColor = Color.FromArgb(18, 18, 22);
            box.ForeColor = Color.FromArgb(230, 234, 242);
            box.BorderStyle = BorderStyle.FixedSingle;
            box.Dock = DockStyle.Fill;

            var bottom = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                Height = 44,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(10, 7, 10, 7),
                BackColor = Color.FromArgb(26, 26, 30)
            };

            var closeBtn = new Button { Text = "Close", Width = 84, Height = 28, FlatStyle = FlatStyle.Flat, ForeColor = Color.White, BackColor = Color.FromArgb(52, 52, 60) };
            closeBtn.Click += (s, e) => Close();

            var copyBtn = new Button { Text = "Copy", Width = 84, Height = 28, FlatStyle = FlatStyle.Flat, ForeColor = Color.White, BackColor = Color.FromArgb(10, 132, 255) };
            copyBtn.Click += (s, e) => { try { Clipboard.SetText(box.Text); } catch { } };

            var refreshBtn = new Button { Text = "Refresh", Width = 84, Height = 28, FlatStyle = FlatStyle.Flat, ForeColor = Color.White, BackColor = Color.FromArgb(52, 52, 60) };
            refreshBtn.Click += (s, e) => LoadReport();

            bottom.Controls.Add(closeBtn);
            bottom.Controls.Add(copyBtn);
            bottom.Controls.Add(refreshBtn);

            Controls.Add(box);
            Controls.Add(bottom);
            LoadReport();
        }

        void LoadReport()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("AddyOS Assistant Diagnostics (" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + ")");
            sb.AppendLine("------------------------------------------------------------");
            sb.AppendLine("Assistant Name   : " + AddyMemory.AssistantName);
            sb.AppendLine("Wake Phrases     : " + string.Join(", ", AddyMemory.WakePhrases().ToArray()));
            sb.AppendLine("Wake Status      : " + AddyWake.StatusText);
            sb.AppendLine("Wake Guard       : Sink=" + AddyWake.HasDictationSink + ", MinConf=" + AddyWake.MinConfidence.ToString("0.00") + " (" + AddyWake.SensitivityLabels[AddyWake.SensitivityIndex] + ")");
            sb.AppendLine("Gemini Key Saved : " + (SecretsStore.Has(SecretsStore.GeminiApiKey) ? "Yes (DPAPI encrypted)" : "No"));
            sb.AppendLine("Live State       : " + AddyLive.CurrentState + " (" + AddyLive.StateLabel() + ")");
            sb.AppendLine("Last Turn TTFA   : " + (AddyLive.LastTurnLatencyMs > 0 ? AddyLive.LastTurnLatencyMs + " ms" : "(none)"));
            sb.AppendLine("Model Selection  : " + AddyLive.ModelSelection);
            sb.AppendLine("Active Model     : " + AddyLive.ActiveModelName);
            sb.AppendLine("Discovered Live  : " + string.Join(", ", AddyLive.DiscoveredModels().ToArray()));
            sb.AppendLine("Microphone       : " + AddyLive.MicDeviceName);
            sb.AppendLine("Last Stage       : " + (string.IsNullOrEmpty(AddyLive.LastStage) ? "(none)" : AddyLive.LastStage));
            sb.AppendLine("Last Close/Error : " + (string.IsNullOrEmpty(AddyLive.LastCloseDetail) ? "(none)" : AddyLive.LastCloseDetail));
            sb.AppendLine();
            sb.AppendLine("Recent dock.log (last 35 lines):");
            sb.AppendLine("------------------------------------------------------------");
            try
            {
                string logPath = Path.Combine(AppPaths.LogDir, "dock.log");
                if (File.Exists(logPath))
                {
                    string[] lines = File.ReadAllLines(logPath);
                    foreach (string line in lines.Skip(Math.Max(0, lines.Length - 35)))
                        sb.AppendLine(line);
                }
                else sb.AppendLine("(dock.log not found)");
            }
            catch (Exception ex) { sb.AppendLine("Error reading dock.log: " + ex.Message); }
            box.Text = sb.ToString();
            box.SelectionStart = box.Text.Length;
            box.ScrollToCaret();
        }

        public static void ShowViewer(IWin32Window owner)
        {
            using (var f = new AddyDiagnosticsForm()) f.ShowDialog(owner);
        }
    }
}
