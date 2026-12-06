using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace AddyOS
{
    sealed class BrainMemoryItem
    {
        public string Id;
        public string Category;
        public string Fact;
        public int Importance;
        public string CreatedUtc;
        public string UpdatedUtc;
    }

    sealed class BrainReminderItem
    {
        public string Id;
        public string Title;
        public string DueLocalIso;
        public string DueUtcIso;
        public string Recurrence;
        public bool Fired;
        public string CreatedUtc;
    }

    static class AddyBrainStore
    {
        static readonly object gate = new object();
        static readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
        static bool initialized;
        static System.Threading.Timer schedulerTimer;
        static string lastBackupDay = "";

        public static string BrainDir
        {
            get
            {
                string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (string.IsNullOrWhiteSpace(docs)) return Path.Combine(AppPaths.DataDir, "memory");
                return Path.Combine(Path.Combine(docs, "AddyOS"), "Brain");
            }
        }

        public static string LegacyDir { get { return Path.Combine(AppPaths.DataDir, "memory"); } }
        public static string BrainJsonPath { get { return Path.Combine(BrainDir, "brain.json"); } }
        public static string RemindersJsonPath { get { return Path.Combine(BrainDir, "reminders.json"); } }
        public static string BackupDir { get { return Path.Combine(BrainDir, "backups"); } }

        public static void EnsureInitialized()
        {
            lock (gate)
            {
                if (initialized) return;
                try
                {
                    Directory.CreateDirectory(BrainDir);
                    MigrateFromLegacyIfNeeded();
                    if (!File.Exists(BrainJsonPath)) AtomicWrite(BrainJsonPath, "[]");
                    if (!File.Exists(RemindersJsonPath)) AtomicWrite(RemindersJsonPath, "[]");
                    initialized = true;
                }
                catch (Exception ex)
                {
                    Program.Log("AddyBrainStore init: " + ex.Message);
                }
            }
        }

        static void MigrateFromLegacyIfNeeded()
        {
            string marker = Path.Combine(BrainDir, ".migrated_v120");
            if (File.Exists(marker)) return;
            try
            {
                if (Directory.Exists(LegacyDir))
                {
                    string[] files = { "PERSONA.md", "USER.md", "MEMORY.md" };
                    foreach (string name in files)
                    {
                        string src = Path.Combine(LegacyDir, name);
                        string dst = Path.Combine(BrainDir, name);
                        if (File.Exists(src) && !File.Exists(dst))
                        {
                            File.Copy(src, dst, false);
                        }
                    }
                    // Import custom facts from legacy MEMORY.md if brain.json isn't created yet.
                    string legacyMem = Path.Combine(LegacyDir, "MEMORY.md");
                    if (File.Exists(legacyMem) && !File.Exists(BrainJsonPath))
                    {
                        var imported = new List<BrainMemoryItem>();
                        foreach (string line in File.ReadAllLines(legacyMem, Encoding.UTF8))
                        {
                            string t = line.Trim();
                            if (!t.StartsWith("- ")) continue;
                            string cat = "Facts";
                            string fact = t.Substring(2).Trim();
                            if (fact.StartsWith("["))
                            {
                                int close = fact.IndexOf(']');
                                if (close > 1)
                                {
                                    cat = fact.Substring(1, close - 1).Trim();
                                    fact = fact.Substring(close + 1).Trim();
                                }
                            }
                            if (fact.Length > 0)
                            {
                                string nowIso = DateTime.UtcNow.ToString("o");
                                imported.Add(new BrainMemoryItem
                                {
                                    Id = Guid.NewGuid().ToString("N").Substring(0, 12),
                                    Category = cat,
                                    Fact = fact,
                                    Importance = 3,
                                    CreatedUtc = nowIso,
                                    UpdatedUtc = nowIso
                                });
                            }
                        }
                        if (imported.Count > 0) AtomicWrite(BrainJsonPath, json.Serialize(imported));
                    }
                }
                AtomicWrite(marker, DateTime.UtcNow.ToString("o"));
            }
            catch (Exception ex) { Program.Log("AddyBrainStore migrate: " + ex.Message); }
        }

        internal static void AtomicWrite(string path, string content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            DailyBackupIfNeeded(path);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, content ?? "", new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }

        static void DailyBackupIfNeeded(string targetPath)
        {
            try
            {
                if (!File.Exists(targetPath)) return;
                string today = DateTime.Now.ToString("yyyy-MM-dd");
                string bakName = Path.GetFileName(targetPath) + "." + today + ".bak";
                string bakPath = Path.Combine(BackupDir, bakName);
                if (lastBackupDay == today && File.Exists(bakPath)) return;
                Directory.CreateDirectory(BackupDir);
                if (!File.Exists(bakPath)) File.Copy(targetPath, bakPath, false);
                lastBackupDay = today;
            }
            catch { }
        }

        static List<BrainMemoryItem> LoadMemoriesUnsafe()
        {
            try
            {
                if (!File.Exists(BrainJsonPath)) return new List<BrainMemoryItem>();
                string raw = File.ReadAllText(BrainJsonPath, Encoding.UTF8);
                return json.Deserialize<List<BrainMemoryItem>>(raw) ?? new List<BrainMemoryItem>();
            }
            catch { return new List<BrainMemoryItem>(); }
        }

        static List<BrainReminderItem> LoadRemindersUnsafe()
        {
            try
            {
                if (!File.Exists(RemindersJsonPath)) return new List<BrainReminderItem>();
                string raw = File.ReadAllText(RemindersJsonPath, Encoding.UTF8);
                return json.Deserialize<List<BrainReminderItem>>(raw) ?? new List<BrainReminderItem>();
            }
            catch { return new List<BrainReminderItem>(); }
        }

        public static void RememberFact(string category, string fact, int importance)
        {
            fact = (fact ?? "").Trim();
            if (fact.Length == 0) return;
            category = string.IsNullOrWhiteSpace(category) ? "Facts" : category.Trim();
            importance = Math.Max(1, Math.Min(5, importance));
            EnsureInitialized();
            lock (gate)
            {
                var items = LoadMemoriesUnsafe();
                BrainMemoryItem existing = items.FirstOrDefault(m => string.Equals(m.Fact, fact, StringComparison.OrdinalIgnoreCase));
                string nowIso = DateTime.UtcNow.ToString("o");
                if (existing != null)
                {
                    existing.Category = category;
                    existing.Importance = Math.Max(existing.Importance, importance);
                    existing.UpdatedUtc = nowIso;
                }
                else
                {
                    items.Add(new BrainMemoryItem
                    {
                        Id = Guid.NewGuid().ToString("N").Substring(0, 12),
                        Category = category,
                        Fact = fact,
                        Importance = importance,
                        CreatedUtc = nowIso,
                        UpdatedUtc = nowIso
                    });
                }
                AtomicWrite(BrainJsonPath, json.Serialize(items));
            }
            AddyMemory.AppendMemoryLineIfMissing(category, fact);
        }

        public static List<BrainMemoryItem> RecallMemories(string query, int limit)
        {
            EnsureInitialized();
            string q = (query ?? "").Trim();
            string[] tokens = Regex.Split(q.ToLowerInvariant(), @"[\s,;]+").Where(t => t.Length > 0).ToArray();
            lock (gate)
            {
                var items = LoadMemoriesUnsafe();
                if (tokens.Length == 0)
                {
                    return items.OrderByDescending(m => m.Importance).ThenByDescending(m => m.UpdatedUtc).Take(limit).ToList();
                }
                var scored = new List<KeyValuePair<int, BrainMemoryItem>>();
                foreach (BrainMemoryItem m in items)
                {
                    string hay = ((m.Category ?? "") + " " + (m.Fact ?? "")).ToLowerInvariant();
                    int score = m.Importance;
                    int hits = 0;
                    foreach (string tok in tokens) if (hay.Contains(tok)) { hits++; score += 10; }
                    if (hay.Contains(q.ToLowerInvariant())) score += 20;
                    if (hits > 0) scored.Add(new KeyValuePair<int, BrainMemoryItem>(score, m));
                }
                return scored.OrderByDescending(p => p.Key).Take(limit).Select(p => p.Value).ToList();
            }
        }

        public static int ForgetFact(string topic)
        {
            string q = (topic ?? "").Trim();
            if (q.Length == 0) return 0;
            EnsureInitialized();
            int removed = 0;
            lock (gate)
            {
                var items = LoadMemoriesUnsafe();
                var kept = new List<BrainMemoryItem>();
                foreach (BrainMemoryItem m in items)
                {
                    if (((m.Fact ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                        || ((m.Category ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0))
                        removed++;
                    else
                        kept.Add(m);
                }
                if (removed > 0) AtomicWrite(BrainJsonPath, json.Serialize(kept));
            }
            removed += AddyMemory.RemoveMemoryLinesMatching(q);
            return removed;
        }

        public static string FormatTopMemories(int maxItems)
        {
            EnsureInitialized();
            lock (gate)
            {
                var items = LoadMemoriesUnsafe();
                if (items.Count == 0) return "";
                var top = items.OrderByDescending(m => m.Importance).ThenByDescending(m => m.UpdatedUtc).Take(maxItems).ToList();
                var sb = new StringBuilder();
                sb.AppendLine("## Structured Brain Highlights");
                foreach (BrainMemoryItem m in top)
                    sb.AppendLine("- [" + m.Category + "] " + m.Fact);
                return sb.ToString().Trim();
            }
        }

        public static bool TryParseDue(string dueOrText, DateTime nowLocal, out DateTime dueLocal)
        {
            dueLocal = DateTime.MinValue;
            string raw = (dueOrText ?? "").Trim();
            if (raw.Length == 0) return false;

            DateTime parsed;
            if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out parsed))
            {
                dueLocal = parsed;
                return true;
            }
            if (DateTime.TryParse(raw, CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal, out parsed))
            {
                dueLocal = parsed;
                return true;
            }

            string low = raw.ToLowerInvariant();
            Match mIn = Regex.Match(low, @"\bin\s+(\d+)\s*(s|sec|secs|second|seconds|m|min|mins|minute|minutes|h|hr|hrs|hour|hours|d|day|days)\b");
            if (mIn.Success)
            {
                int n = int.Parse(mIn.Groups[1].Value, CultureInfo.InvariantCulture);
                string u = mIn.Groups[2].Value;
                if (u.StartsWith("s")) dueLocal = nowLocal.AddSeconds(n);
                else if (u.StartsWith("m")) dueLocal = nowLocal.AddMinutes(n);
                else if (u.StartsWith("h")) dueLocal = nowLocal.AddHours(n);
                else dueLocal = nowLocal.AddDays(n);
                return true;
            }

            DateTime dateBase = nowLocal.Date;
            bool hasDay = false;
            if (low.Contains("day after tomorrow")) { dateBase = nowLocal.Date.AddDays(2); hasDay = true; }
            else if (low.Contains("tomorrow")) { dateBase = nowLocal.Date.AddDays(1); hasDay = true; }
            else if (low.Contains("today") || low.Contains("tonight")) { dateBase = nowLocal.Date; hasDay = true; }
            else
            {
                string[] dayNames = { "sunday", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday" };
                for (int i = 0; i < dayNames.Length; i++)
                {
                    if (low.Contains(dayNames[i]))
                    {
                        int delta = (i - (int)nowLocal.DayOfWeek + 7) % 7;
                        if (delta == 0 || low.Contains("next " + dayNames[i])) delta = delta == 0 ? 7 : delta;
                        dateBase = nowLocal.Date.AddDays(delta);
                        hasDay = true;
                        break;
                    }
                }
            }

            int hour = 9, minute = 0;
            bool hasTime = false;
            Match mTime = Regex.Match(low, @"\b(\d{1,2})(?::(\d{2}))?\s*(am|pm)?\b");
            while (mTime.Success)
            {
                int h = int.Parse(mTime.Groups[1].Value, CultureInfo.InvariantCulture);
                int min = mTime.Groups[2].Success ? int.Parse(mTime.Groups[2].Value, CultureInfo.InvariantCulture) : 0;
                string ap = mTime.Groups[3].Success ? mTime.Groups[3].Value : "";
                bool looksLikeTime = ap.Length > 0 || mTime.Groups[2].Success;
                if (looksLikeTime && h >= 0 && h <= 23 && min >= 0 && min <= 59)
                {
                    if (ap == "pm" && h < 12) h += 12;
                    else if (ap == "am" && h == 12) h = 0;
                    hour = h; minute = min; hasTime = true;
                    break;
                }
                mTime = mTime.NextMatch();
            }
            if (!hasTime && low.Contains("evening")) { hour = 19; minute = 0; hasTime = true; }
            else if (!hasTime && low.Contains("tonight")) { hour = 20; minute = 0; hasTime = true; }
            else if (!hasTime && low.Contains("afternoon")) { hour = 14; minute = 0; hasTime = true; }

            if (hasDay || hasTime)
            {
                dueLocal = dateBase.AddHours(hour).AddMinutes(minute);
                if (!hasDay && dueLocal <= nowLocal) dueLocal = dueLocal.AddDays(1);
                return true;
            }
            return false;
        }

        public static BrainReminderItem AddReminder(string title, string dueIsoOrText, string recurrence, out string error)
        {
            error = null;
            title = (title ?? "").Trim();
            if (title.Length == 0) { error = "Missing reminder title."; return null; }
            DateTime dueLocal;
            if (!TryParseDue(string.IsNullOrWhiteSpace(dueIsoOrText) ? title : dueIsoOrText, DateTime.Now, out dueLocal))
            {
                dueLocal = DateTime.Now.AddHours(1);
            }
            EnsureInitialized();
            string nowIso = DateTime.UtcNow.ToString("o");
            var item = new BrainReminderItem
            {
                Id = Guid.NewGuid().ToString("N").Substring(0, 10),
                Title = title,
                DueLocalIso = dueLocal.ToString("yyyy-MM-ddTHH:mm:ss"),
                DueUtcIso = dueLocal.ToUniversalTime().ToString("o"),
                Recurrence = (recurrence ?? "").Trim().ToLowerInvariant(),
                Fired = false,
                CreatedUtc = nowIso
            };
            lock (gate)
            {
                var list = LoadRemindersUnsafe();
                list.Add(item);
                AtomicWrite(RemindersJsonPath, json.Serialize(list));
            }
            try
            {
                DockForm dock = DockForm.Instance;
                if (dock != null && dock.IsHandleCreated && dueLocal.Date == DateTime.Today)
                {
                    dock.BeginInvoke((Action)(() =>
                    {
                        try
                        {
                            IslandNote n = IslandNotes.Parse(title + " " + dueLocal.ToString("h:mm tt"), DateTime.Now);
                            if (n != null) IslandNotes.Add(n);
                        }
                        catch { }
                    }));
                }
            }
            catch { }
            return item;
        }

        public static List<BrainReminderItem> ListReminders(bool includeFired)
        {
            EnsureInitialized();
            lock (gate)
            {
                var list = LoadRemindersUnsafe();
                return list.Where(r => includeFired || !r.Fired).OrderBy(r => r.DueUtcIso).ToList();
            }
        }

        public static int DeleteReminder(string query)
        {
            string q = (query ?? "").Trim();
            if (q.Length == 0) return 0;
            EnsureInitialized();
            int removed = 0;
            lock (gate)
            {
                var list = LoadRemindersUnsafe();
                var kept = new List<BrainReminderItem>();
                foreach (BrainReminderItem r in list)
                {
                    if ((r.Title ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || string.Equals(r.Id, q, StringComparison.OrdinalIgnoreCase))
                        removed++;
                    else
                        kept.Add(r);
                }
                if (removed > 0) AtomicWrite(RemindersJsonPath, json.Serialize(kept));
            }
            return removed;
        }

        public static string UpcomingSummary(int maxItems)
        {
            var open = ListReminders(false);
            if (open.Count == 0) return "";
            var sb = new StringBuilder();
            sb.AppendLine("## Upcoming Reminders");
            foreach (BrainReminderItem r in open.Take(maxItems))
                sb.AppendLine("- " + r.Title + " (due " + r.DueLocalIso + (string.IsNullOrEmpty(r.Recurrence) ? "" : ", repeats " + r.Recurrence) + ")");
            return sb.ToString().Trim();
        }

        public static void StartScheduler()
        {
            EnsureInitialized();
            if (schedulerTimer != null) return;
            schedulerTimer = new System.Threading.Timer(_ => CheckDueReminders(), null, 5000, 15000);
        }

        public static void CheckDueReminders()
        {
            var dueNow = new List<BrainReminderItem>();
            lock (gate)
            {
                var list = LoadRemindersUnsafe();
                DateTime nowUtc = DateTime.UtcNow;
                bool changed = false;
                foreach (BrainReminderItem r in list)
                {
                    if (r.Fired) continue;
                    DateTime dueUtc;
                    if (!DateTime.TryParse(r.DueUtcIso, null, DateTimeStyles.RoundtripKind, out dueUtc)) continue;
                    if (dueUtc.ToUniversalTime() <= nowUtc)
                    {
                        dueNow.Add(new BrainReminderItem { Id = r.Id, Title = r.Title, DueLocalIso = r.DueLocalIso, Recurrence = r.Recurrence });
                        if (r.Recurrence == "daily" || r.Recurrence == "weekly" || r.Recurrence == "weekdays")
                        {
                            DateTime nextLocal = dueUtc.ToLocalTime();
                            while (nextLocal <= DateTime.Now)
                            {
                                if (r.Recurrence == "daily") nextLocal = nextLocal.AddDays(1);
                                else if (r.Recurrence == "weekly") nextLocal = nextLocal.AddDays(7);
                                else
                                {
                                    do { nextLocal = nextLocal.AddDays(1); }
                                    while (nextLocal.DayOfWeek == DayOfWeek.Saturday || nextLocal.DayOfWeek == DayOfWeek.Sunday);
                                }
                            }
                            r.DueLocalIso = nextLocal.ToString("yyyy-MM-ddTHH:mm:ss");
                            r.DueUtcIso = nextLocal.ToUniversalTime().ToString("o");
                        }
                        else
                        {
                            r.Fired = true;
                        }
                        changed = true;
                    }
                }
                if (changed) AtomicWrite(RemindersJsonPath, json.Serialize(list));
            }

            foreach (BrainReminderItem r in dueNow)
            {
                FireReminderNotification(r);
            }
        }

        static void FireReminderNotification(BrainReminderItem r)
        {
            Program.Log("AddyBrain reminder due: " + r.Title);
            AddyWake.PlayChime();
            try
            {
                UpdateToast.Notify(AddyMemory.AssistantName + " Reminder", r.Title, 10);
            }
            catch { }
            try
            {
                if (AddyLive.IsActive) AddyLive.SendText("Reminder due now: Tell Boss concisely about '" + r.Title + "'.");
            }
            catch { }
        }

        public static bool ExportBackupZip(IWin32Window owner)
        {
            EnsureInitialized();
            using (var dlg = new SaveFileDialog
            {
                Title = "Export AddyOS Brain Backup",
                Filter = "Zip archive (*.zip)|*.zip",
                FileName = "AddyOS-Brain-" + DateTime.Now.ToString("yyyyMMdd") + ".zip"
            })
            {
                if (dlg.ShowDialog(owner) != DialogResult.OK) return false;
                try
                {
                    if (File.Exists(dlg.FileName)) File.Delete(dlg.FileName);
                    lock (gate)
                    {
                        using (ZipArchive z = ZipFile.Open(dlg.FileName, ZipArchiveMode.Create))
                        {
                            string[] names = { "brain.json", "reminders.json", "PERSONA.md", "USER.md", "MEMORY.md" };
                            foreach (string n in names)
                            {
                                string p = Path.Combine(BrainDir, n);
                                if (File.Exists(p)) z.CreateEntryFromFile(p, n, CompressionLevel.Optimal);
                            }
                        }
                    }
                    return true;
                }
                catch (Exception ex)
                {
                    MacBox.Show(owner, "Export failed:\n" + ex.Message, "AddyOS", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
            }
        }

        public static bool ImportBackupZip(IWin32Window owner)
        {
            EnsureInitialized();
            using (var dlg = new MacOpenDialog { Title = "Import AddyOS Brain Backup", Filter = "Zip archive (*.zip)|*.zip" })
            {
                if (dlg.ShowDialog(owner) != DialogResult.OK) return false;
                try
                {
                    lock (gate)
                    {
                        using (ZipArchive z = ZipFile.OpenRead(dlg.FileName))
                        {
                            var allowed = new HashSet<string>(new[] { "brain.json", "reminders.json", "PERSONA.md", "USER.md", "MEMORY.md" }, StringComparer.OrdinalIgnoreCase);
                            foreach (ZipArchiveEntry e in z.Entries)
                            {
                                string name = Path.GetFileName(e.FullName);
                                if (!allowed.Contains(name)) continue;
                                using (var sr = new StreamReader(e.Open(), Encoding.UTF8))
                                    AtomicWrite(Path.Combine(BrainDir, name), sr.ReadToEnd());
                            }
                        }
                    }
                    return true;
                }
                catch (Exception ex)
                {
                    MacBox.Show(owner, "Import failed:\n" + ex.Message, "AddyOS", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
            }
        }
    }
}
