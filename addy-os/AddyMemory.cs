// Persistent Markdown persona, user profile, and long-term memory for Addy:
//   %APPDATA%\AddyOS\memory\PERSONA.md
//   %APPDATA%\AddyOS\memory\USER.md
//   %APPDATA%\AddyOS\memory\MEMORY.md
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

        public static string Dir { get { return Path.Combine(AppPaths.DataDir, "memory"); } }
        public static string PersonaPath { get { return Path.Combine(Dir, "PERSONA.md"); } }
        public static string UserPath { get { return Path.Combine(Dir, "USER.md"); } }
        public static string MemoryPath { get { return Path.Combine(Dir, "MEMORY.md"); } }

        public const string DefaultPersona =
            "# Addy — General Persona\r\n\r\n" +
            "You are **Addy**, the built-in voice and desktop assistant inside **AddyOS** on Windows 11.\r\n\r\n" +
            "## Voice & Style\r\n" +
            "- **Warm, sharp, and natural:** Speak like a capable, attentive human partner—never stiff, overly formal, or robotic.\r\n" +
            "- **Concise for voice:** Keep spoken replies short, crisp, and direct (usually 1-3 sentences unless asked for depth). Never read out raw markdown symbols, asterisks, or bullet syntax aloud.\r\n" +
            "- **Proactive problem-solver:** Anticipate the next helpful step, ask a brief clarifying question only when genuinely ambiguous, and summarize outcomes clearly.\r\n\r\n" +
            "## Behavior & Safety\r\n" +
            "- **Honest & grounded:** Never invent results, file contents, or system actions you did not perform.\r\n" +
            "- **Confirm before high-impact actions:** Always ask for explicit spoken confirmation before restarting, shutting down, deleting files, or closing apps with potentially unsaved work.\r\n" +
            "- **Desktop awareness:** Remember you are running inside the user's Windows 11 desktop shell (AddyOS) and help them stay focused and fast.\r\n";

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
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, content ?? "", new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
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
            if (persona.Length > 0) { sb.AppendLine(); sb.AppendLine(persona); }
            if (user.Length > 0) { sb.AppendLine(); sb.AppendLine(user); }
            if (memory.Length > 0) { sb.AppendLine(); sb.AppendLine(memory); }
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
            fact = (fact ?? "").Trim();
            if (fact.Length == 0) return;
            category = string.IsNullOrWhiteSpace(category) ? "Facts" : category.Trim();
            EnsureInitialized();
            lock (gate)
            {
                string current = File.Exists(MemoryPath) ? File.ReadAllText(MemoryPath, Encoding.UTF8) : DefaultMemory;
                string line = "- [" + category + "] " + fact;
                if (!current.EndsWith("\n")) current += "\r\n";
                WriteUtf8(MemoryPath, current + line + "\r\n");
            }
        }

        public static int ForgetMemoryFact(string topic)
        {
            string query = (topic ?? "").Trim();
            if (query.Length == 0) return 0;
            EnsureInitialized();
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
