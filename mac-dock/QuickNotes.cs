// Quick Note's notes (quick-notes.json in the data folder). QuickNote.Text is the current note, which the dock widget
// and the island card show; the expanded view (QuickNotesView.cs) lists and edits all of them.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace MacDock
{
    sealed class NoteItem
    {
        public string Id = Guid.NewGuid().ToString("N");
        public string Text = "";            // "\r\n" line ends
        public DateTime Modified = DateTime.UtcNow;
        public bool Pinned;
    }

    static class QuickNotes
    {
        public static string Folder = AppPaths.DataDir;     // the picture test hook points this elsewhere
        static string FilePath { get { return Path.Combine(Folder, "quick-notes.json"); } }
        static List<NoteItem> items = new List<NoteItem>();
        static string current;
        static DateTime stamp;
        static int checkedAt;
        static bool loaded;

        public static List<NoteItem> All { get { Load(); return items; } }
        public static NoteItem Find(string id) { return All.Find(n => n.Id == id); }

        // The note last opened or written; the newest when that one is gone.
        public static NoteItem Current
        {
            get
            {
                NoteItem n = Find(current);
                if (n == null) foreach (NoteItem i in items) if (n == null || i.Modified > n.Modified) n = i;
                return n;
            }
        }

        public static void Select(NoteItem n) { if (n != null && current != n.Id) { current = n.Id; Save(); } }

        public static NoteItem Create()
        {
            Load();
            var n = new NoteItem();
            items.Add(n); current = n.Id; Save();
            return n;
        }

        public static void Write(NoteItem n, string text) { n.Text = text; n.Modified = DateTime.UtcNow; current = n.Id; Save(); }
        public static void TogglePin(string id) { NoteItem n = Find(id); if (n != null) { n.Pinned = !n.Pinned; Save(); } }
        public static void Remove(NoteItem n) { All.RemoveAll(i => i.Id == n.Id); Save(); }
        public static void Restore(NoteItem n) { All.Add(n); current = n.Id; Save(); }

        static void Load()
        {
            if (loaded && Environment.TickCount - checkedAt < 500) return;
            checkedAt = Environment.TickCount;
            try
            {
                string f = FilePath;
                if (!File.Exists(f)) { if (!loaded) Migrate(); loaded = true; return; }
                DateTime t = File.GetLastWriteTimeUtc(f);
                if (loaded && t == stamp) return;
                string json = File.ReadAllText(f, Encoding.UTF8);
                try { Parse(json); }
                catch (Exception e)
                {
                    // Keep the unreadable file aside rather than writing over it.
                    Program.Log("Quick notes file: " + e.Message);
                    File.Copy(f, Path.Combine(Folder, "quick-notes.bad-" + DateTime.Now.Ticks + ".json"));
                }
                stamp = t; loaded = true;
            }
            catch (Exception e) { Program.Log("Quick notes: " + e.Message); }
        }

        static void Parse(string json)
        {
            var root = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json);
            var list = new List<NoteItem>();
            foreach (Dictionary<string, object> d in (object[])root["notes"])
                list.Add(new NoteItem { Id = (string)d["id"], Text = (string)d["text"], Modified = new DateTime(d.ContainsKey("modified") ? Convert.ToInt64(d["modified"]) : 0, DateTimeKind.Utc), Pinned = d.ContainsKey("pinned") && Convert.ToBoolean(d["pinned"]) });
            items = list;
            current = root.ContainsKey("current") ? root["current"] as string : null;
        }

        // The single note of earlier versions becomes the first note; its file stays where it is.
        static void Migrate()
        {
            string f = Path.Combine(Folder, "widget-note.txt");
            if (!File.Exists(f)) f = Path.Combine(Folder, "island-sticky.txt");
            if (!File.Exists(f)) return;
            string t = File.ReadAllText(f, Encoding.UTF8);
            if (t.Trim().Length == 0) return;
            var n = new NoteItem { Text = t, Modified = File.GetLastWriteTimeUtc(f) };
            items.Add(n); current = n.Id; loaded = true; Save();
        }

        static void Save()
        {
            if (!loaded) return; // never write over notes that could not be read
            checkedAt = Environment.TickCount;
            try
            {
                var notes = items.ConvertAll(n => new Dictionary<string, object> { { "id", n.Id }, { "text", n.Text }, { "modified", n.Modified.Ticks }, { "pinned", n.Pinned } });
                string json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(new Dictionary<string, object> { { "current", current }, { "notes", notes } });
                Directory.CreateDirectory(Folder);
                string f = FilePath, tmp = f + ".tmp";
                File.WriteAllText(tmp, json, Encoding.UTF8);
                if (File.Exists(f)) File.Replace(tmp, f, null); else File.Move(tmp, f);
                stamp = File.GetLastWriteTimeUtc(f);
            }
            catch (Exception e) { Program.Log("Quick notes save: " + e.Message); }
        }
    }

    static class QuickNote
    {
        public static string Text
        {
            get { NoteItem n = QuickNotes.Current; return n == null ? "" : n.Text; }
            set
            {
                NoteItem n = QuickNotes.Current;
                if (n == null) { if (string.IsNullOrEmpty(value)) return; n = QuickNotes.Create(); }
                QuickNotes.Write(n, value);
            }
        }
    }
}
