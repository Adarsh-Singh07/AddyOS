// Persistent Markdown persona, user profile, and long-term memory for Addy:
//   %UserProfile%\Documents\AddyOS\Brain\PERSONA.md
//   %UserProfile%\Documents\AddyOS\Brain\USER.md
//   %UserProfile%\Documents\AddyOS\Brain\MEMORY.md
// Loaded and injected into Gemini Live's systemInstruction on every session start.

using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace AddyOS
{
    static class AddyMemory
    {
        const int MaxCharsPerFile = 3500;
        static readonly object gate = new object();

        public static string AssistantName
        {
            get
            {
                string raw = SetCfg.Get("addy-name");
                if (string.IsNullOrWhiteSpace(raw)) return "Addy";
                string cleaned = raw.Trim();
                return cleaned.Length > 32 ? cleaned.Substring(0, 32) : cleaned;
            }
            set
            {
                string cleaned = string.IsNullOrWhiteSpace(value) ? "Addy" : value.Trim();
                if (cleaned.Length > 32) cleaned = cleaned.Substring(0, 32);
                SetCfg.Set("addy-name", cleaned, false);
            }
        }

        public static string WakePhrase { get { return "Hey " + AssistantName; } }

        public const string DefaultGreetings = "Hey, Hi, Hello, OK, Okay, Yo, Wake up, Listen";

        public static string WakeGreetingsRaw
        {
            get
            {
                string raw = (SetCfg.Get("addy-greetings") ?? "").Trim();
                return raw.Length > 0 ? raw : DefaultGreetings;
            }
            set
            {
                string cleaned = string.IsNullOrWhiteSpace(value) ? DefaultGreetings : value.Trim();
                SetCfg.Set("addy-greetings", cleaned, false);
            }
        }

        public static System.Collections.Generic.List<string> WakePhrases()
        {
            string name = AssistantName;
            var phrases = new System.Collections.Generic.List<string>();
            foreach (string part in WakeGreetingsRaw.Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string prefix = part.Trim();
                if (prefix.Length == 0) continue;
                string full = prefix.EndsWith(name, StringComparison.OrdinalIgnoreCase) ? prefix : (prefix + " " + name);
                if (!phrases.Exists(x => string.Equals(x, full, StringComparison.OrdinalIgnoreCase)))
                    phrases.Add(full);
            }
            if (phrases.Count == 0) phrases.Add("Hey " + name);
            return phrases;
        }

        public static string Dir { get { return AddyBrainStore.BrainDir; } }
        public static string PersonaPath { get { return Path.Combine(Dir, "PERSONA.md"); } }
        public static string UserPath { get { return Path.Combine(Dir, "USER.md"); } }
        public static string MemoryPath { get { return Path.Combine(Dir, "MEMORY.md"); } }

        public const string DefaultPersona =
            "# {ASSISTANT_NAME} — General Persona\r\n\r\n" +
            "You are **{ASSISTANT_NAME}**, the built-in personal voice and desktop assistant inside **AddyOS** on Windows 11. Address the user warmly and crisply as **Boss** when appropriate.\r\n\r\n" +
            "## Voice & Style\r\n" +
            "- **Sharp, warm, loyal, and alive:** Respond like a fast, dependable right-hand assistant—confident, helpful, never stiff or robotic.\r\n" +
            "- **Ultra-concise & action-first:** Keep spoken replies to 1-2 short natural sentences unless asked to explain in detail. Never read markdown syntax aloud.\r\n" +
            "- **Execute tools immediately:** When Boss asks to open an app, play music, adjust settings, remember a fact, or set a reminder, call the tool right away without over-explaining first.\r\n" +
            "- **Proactive memory:** Use `remember_fact` whenever Boss mentions useful preferences, ongoing projects, contacts, or routines.\r\n\r\n" +
            "## Behavior & Safety\r\n" +
            "- **Honest & grounded:** Never invent results or actions you did not execute.\r\n" +
            "- **Confirm before high-impact actions:** Always ask brief confirmation before restarting, shutting down, or closing apps with potentially unsaved work.\r\n" +
            "- **Instant dismiss:** If Boss says bye, close, stop, or go to sleep, give a quick acknowledgment like \"Got it, Boss\" and call `dismiss_assistant`.\r\n";

        public static string BuildWakeGreetingCue()
        {
            int h = DateTime.Now.Hour;
            string slot = h >= 5 && h < 12 ? "Morning" : h >= 12 && h < 17 ? "Afternoon" : h >= 17 && h < 22 ? "Evening" : "Late Night";
            return "[SYSTEM WAKE EVENT] Local time is " + DateTime.Now.ToString("h:mm tt") + " (" + slot + "). Boss just woke you up. Greet Boss immediately in 1 very short, natural spoken sentence fitting this " + slot + " vibe (for example: 'Yes Boss, good " + slot.ToLowerInvariant() + "! How can I help?' or 'Yes Boss, I'm here—what do you need?' or 'Yes Boss, late night grind—how can I help?').";
        }

        public const string DefaultUser =
            "# User Profile\r\n\r\n" +
            "Fill in any details you want Addy to know at the start of every session.\r\n\r\n" +
            "- **Name:** \r\n" +
            "- **Role / Work:** \r\n" +
            "- **Preferred Tone:** Direct, friendly, concise\r\n" +
            "- **Timezone / Location:** \r\n" +
            "- **Favorite Apps & Workflows:** \r\n" +
            "- **Notes:** \r\n";

        public const string DefaultMemory =
            "# Addy Long-Term Memory\r\n\r\n" +
            "Persistent facts, preferences, and ongoing projects remembered across sessions.\r\n\r\n" +
            "## Preferences\r\n\r\n" +
            "## Ongoing Projects\r\n\r\n" +
            "## Facts\r\n";

        public static void EnsureInitialized()
        {
            AddyBrainStore.EnsureInitialized();
            lock (gate)
            {
                try
                {
                    Directory.CreateDirectory(Dir);
                    if (!File.Exists(PersonaPath)) WriteUtf8(PersonaPath, DefaultPersona);
                    if (!File.Exists(UserPath)) WriteUtf8(UserPath, DefaultUser);
                    if (!File.Exists(MemoryPath)) WriteUtf8(MemoryPath, DefaultMemory);
                }
                catch (Exception ex) { Program.Log("AddyMemory init: " + ex.Message); }
            }
        }

        static void WriteUtf8(string path, string content)
        {
            AddyBrainStore.AtomicWrite(path, content);
        }

        static string ReadTrimmed(string path, int maxChars)
        {
            try
            {
                if (!File.Exists(path)) return "";
                string text = File.ReadAllText(path, Encoding.UTF8).Trim();
                if (text.Length > maxChars) text = text.Substring(0, maxChars) + "\n...(truncated)";
                return text;
            }
            catch (Exception ex) { Program.Log("AddyMemory read: " + ex.Message); return ""; }
        }

        public static string BuildSystemInstruction()
        {
            EnsureInitialized();
            string name = AssistantName;
            string persona, user, memory;
            lock (gate)
            {
                persona = ReadTrimmed(PersonaPath, MaxCharsPerFile).Replace("{ASSISTANT_NAME}", name);
                user = ReadTrimmed(UserPath, MaxCharsPerFile).Replace("{ASSISTANT_NAME}", name);
                memory = ReadTrimmed(MemoryPath, MaxCharsPerFile).Replace("{ASSISTANT_NAME}", name);
            }
            var sb = new StringBuilder();
            sb.AppendLine("Your assistant name is \"" + name + "\" (the user addresses you as \"" + WakePhrase + "\" or \"" + name + "\"). Always identify as " + name + ".");
            sb.AppendLine("Current local date and time: " + DateTime.Now.ToString("dddd, d MMMM yyyy, h:mm tt") + ".");
            sb.AppendLine("Platform: Windows 11 desktop running AddyOS.");
            string brainSummary = AddyBrainStore.FormatTopMemories(12);
            string reminderSummary = AddyBrainStore.UpcomingSummary(6);
            if (persona.Length > 0) { sb.AppendLine(); sb.AppendLine(persona); }
            if (user.Length > 0) { sb.AppendLine(); sb.AppendLine(user); }
            if (memory.Length > 0) { sb.AppendLine(); sb.AppendLine(memory); }
            if (brainSummary.Length > 0) { sb.AppendLine(); sb.AppendLine(brainSummary); }
            if (reminderSummary.Length > 0) { sb.AppendLine(); sb.AppendLine(reminderSummary); }
            return sb.ToString().Trim();
        }

        public static string PathOf(string kind)
        {
            EnsureInitialized();
            switch ((kind ?? "").ToUpperInvariant())
            {
                case "PERSONA": return PersonaPath;
                case "USER": return UserPath;
                case "MEMORY": return MemoryPath;
                default: return MemoryPath;
            }
        }

        public static string DefaultOf(string kind)
        {
            switch ((kind ?? "").ToUpperInvariant())
            {
                case "PERSONA": return DefaultPersona;
                case "USER": return DefaultUser;
                case "MEMORY": return DefaultMemory;
                default: return DefaultMemory;
            }
        }

        public static void OpenInEditor(string kind)
        {
            string path = PathOf(kind);
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
            catch { try { Process.Start("notepad.exe", "\"" + path + "\""); } catch (Exception ex) { Program.Log("AddyMemory open: " + ex.Message); } }
        }

        public static bool ImportFile(IWin32Window owner, string kind)
        {
            string dest = PathOf(kind);
            using (var dlg = new MacOpenDialog { Title = "Import " + kind + ".md", Filter = "Markdown (*.md)|*.md|Text (*.txt)|*.txt|All files (*.*)|*.*" })
            {
                if (dlg.ShowDialog(owner) != DialogResult.OK) return false;
                try
                {
                    string text = File.ReadAllText(dlg.FileName, Encoding.UTF8);
                    lock (gate) WriteUtf8(dest, text);
                    return true;
                }
                catch (Exception ex)
                {
                    MacBox.Show(owner, "Could not import file:\n" + ex.Message, "AddyOS", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
            }
        }

        public static bool ExportFile(IWin32Window owner, string kind)
        {
            string src = PathOf(kind);
            using (var dlg = new SaveFileDialog { Title = "Export " + kind + ".md", Filter = "Markdown (*.md)|*.md", FileName = kind.ToUpperInvariant() + ".md" })
            {
                if (dlg.ShowDialog(owner) != DialogResult.OK) return false;
                try
                {
                    lock (gate) File.Copy(src, dlg.FileName, true);
                    return true;
                }
                catch (Exception ex)
                {
                    MacBox.Show(owner, "Could not export file:\n" + ex.Message, "AddyOS", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
            }
        }

        public static void ResetFile(string kind)
        {
            string dest = PathOf(kind);
            lock (gate) WriteUtf8(dest, DefaultOf(kind));
        }

        public static void AppendMemoryFact(string category, string fact)
        {
            AddyBrainStore.RememberFact(category, fact, 3);
        }

        internal static void AppendMemoryLineIfMissing(string category, string fact)
        {
            fact = (fact ?? "").Trim();
            if (fact.Length == 0) return;
            category = string.IsNullOrWhiteSpace(category) ? "Facts" : category.Trim();
            lock (gate)
            {
                string current = File.Exists(MemoryPath) ? File.ReadAllText(MemoryPath, Encoding.UTF8) : DefaultMemory;
                string line = "- [" + category + "] " + fact;
                if (current.IndexOf(fact, StringComparison.OrdinalIgnoreCase) >= 0) return;
                if (!current.EndsWith("\n")) current += "\r\n";
                WriteUtf8(MemoryPath, current + line + "\r\n");
            }
        }

        public static int ForgetMemoryFact(string topic)
        {
            return AddyBrainStore.ForgetFact(topic);
        }

        internal static int RemoveMemoryLinesMatching(string query)
        {
            query = (query ?? "").Trim();
            if (query.Length == 0) return 0;
            lock (gate)
            {
                if (!File.Exists(MemoryPath)) return 0;
                string[] lines = File.ReadAllLines(MemoryPath, Encoding.UTF8);
                var kept = new System.Collections.Generic.List<string>();
                int removed = 0;
                foreach (string line in lines)
                {
                    if (line.TrimStart().StartsWith("-") && line.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                        removed++;
                    else
                        kept.Add(line);
                }
                if (removed > 0) WriteUtf8(MemoryPath, string.Join("\r\n", kept.ToArray()) + "\r\n");
                return removed;
            }
        }
    }
}
