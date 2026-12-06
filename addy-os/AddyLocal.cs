// Addy assistant engine hanger & comprehensive Settings UI (Gemini Live + Wake Word + .md Persona/Memory).

using System;
using System.Collections.Generic;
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
            Toggle(wake, "\"" + wakePhrase + "\" wake word (zero-cost local)", AddyWake.Enabled, v => { AddyWake.Enabled = v; BuildPage("island-addy"); });
            Toggle(wake, "Mute \"" + wakePhrase + "\" listener", AddyWake.Muted, v => { AddyWake.Muted = v; BuildPage("island-addy"); });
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
            Note("Gemini Live stays disconnected while waiting for \"" + wakePhrase + "\" \u2014 zero API cost when idle.");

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
            SecretField(api, "Gemini API key", SecretsStore.GeminiApiKey, "Test Connection", AddyLive.TestConnection);
            Toggle(api, "Extended Thinking (gemini-3.8-live-extended-thinking)", AddyLive.ExtendedThinking, v => { AddyLive.ExtendedThinking = v; BuildPage("island-addy"); });
            Info(api, "Active model", AddyLive.ModelName);
            int vi = Math.Max(0, Array.IndexOf(AddyLive.Voices, AddyLive.VoiceName));
            PickerRow(api, assistantName + " voice", AddyLive.Voices, vi, i => { AddyLive.VoiceName = AddyLive.Voices[i]; return true; }, "Could not change voice.");
            Note("Your Gemini API key is encrypted per-user with Windows DPAPI in %APPDATA%\\AddyOS\\secrets.dat.");

            Head("Persona & Memory (.md)");
            AddyMemory.EnsureInitialized();
            AddMemoryCard("PERSONA", "Addy Persona (PERSONA.md)", "Reset to default persona");
            AddMemoryCard("USER", "User Profile (USER.md)", "Reset user profile");
            AddMemoryCard("MEMORY", "Long-Term Memory (MEMORY.md)", "Clear memory");
            Note("Edit or share these Markdown files in %APPDATA%\\AddyOS\\memory\\ — injected into Addy on session start.");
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
}
