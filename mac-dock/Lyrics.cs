// Lyrics for Now Playing, from LRCLIB (https://lrclib.net, no key). Only title, artist, album and duration are
// sent, and only while "Allow internet features" is on. Answers are kept per track in DataDir\lyrics; a "none
// found" answer expires after a few days. Settings keys: island-lyrics, island-lyrics-pill (both on by default).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace MacDock
{
    sealed class LyricLine
    {
        public double Time; // seconds
        public string Text;
    }

    // Never changed once published (the UI reads it while a worker publishes the next one).
    sealed class Lyrics
    {
        public enum Kind { Loading, Synced, Plain, None, Instrumental, Error }
        public Kind State;
        public LyricLine[] Lines; // Synced: timed; Plain: Time unused
        public DateTime At = DateTime.UtcNow;

        public bool Has { get { return State == Kind.Synced || State == Kind.Plain; } }

        // The line sung at this position; -1 before the first.
        public int LineAt(double seconds)
        {
            int lo = 0, hi = Lines.Length - 1, found = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (Lines[mid].Time <= seconds) { found = mid; lo = mid + 1; } else hi = mid - 1;
            }
            return found;
        }
    }

    static class LyricsFeed
    {
        public const string Key = "island-lyrics", PillKey = "island-lyrics-pill"; // expanded card; playing pill
        const string Api = "https://lrclib.net/api/";
        const double NoneDays = 3, RetrySeconds = 60;
        static readonly string Dir = Path.Combine(AppPaths.DataDir, "lyrics");
        static readonly object gate = new object();
        static readonly Dictionary<string, Lyrics> memory = new Dictionary<string, Lyrics>();
        static string wantedTitle, wantedArtist, wantedAlbum, wantedKey;

        public static bool On { get { return SetCfg.GetBool(Key, true); } }
        public static bool PillOn { get { return SetCfg.GetBool(PillKey, true); } }

        // The current track's lyrics (never blocks); null when both lyrics switches or internet features are off.
        public static Lyrics For(MediaInfo m)
        {
            if (m == null || !(On || PillOn) || !NetCfg.Allowed) return null;
            string title = m.Title ?? "", artist = m.Artist ?? "", album = m.Album ?? "";
            lock (gate)
            {
                if (title != wantedTitle || artist != wantedArtist || album != wantedAlbum)
                {
                    wantedTitle = title; wantedArtist = artist; wantedAlbum = album;
                    wantedKey = title + "\n" + artist + "\n" + album;
                }
                Lyrics l;
                if (memory.TryGetValue(wantedKey, out l)
                    && !(l.State == Lyrics.Kind.Error && (DateTime.UtcNow - l.At).TotalSeconds > RetrySeconds)
                    && !(l.State == Lyrics.Kind.None && (DateTime.UtcNow - l.At).TotalDays > NoneDays)) return l;
                if (memory.Count > 40) memory.Clear();
                memory[wantedKey] = l = new Lyrics { State = Lyrics.Kind.Loading };
                string key = wantedKey;
                ThreadPool.QueueUserWorkItem(_ => Load(key, title, artist, album));
                return l;
            }
        }

        static void Load(string key, string title, string artist, string album)
        {
            Lyrics result;
            try
            {
                Thread.Sleep(1500); // the timeline often arrives after the title; skipped tracks are not looked up
                lock (gate) if (key != wantedKey) { memory.Remove(key); return; }
                MediaTimeline t = MediaFeed.Timeline;
                int duration = t == null ? 0 : (int)Math.Round(t.Duration);
                string file = Path.Combine(Dir, Hash("v2\n" + title.ToLowerInvariant() + "\n" + artist.ToLowerInvariant() + "\n" + duration) + ".txt");
                result = ReadCache(file);
                if (result == null)
                {
                    string kind, text;
                    Fetch(title, artist, album, duration, out kind, out text);
                    WriteCache(file, kind, text);
                    result = Build(kind, text);
                    Program.Log("Lyrics: " + result.State + (result.Lines == null ? "" : " " + result.Lines.Length + " lines") + " for \"" + title + "\" by \"" + artist + "\", album \"" + album + "\", " + duration + " s");
                }
                else Program.Log("Lyrics: " + result.State + " from cache for \"" + title + "\"");
            }
            catch (Exception ex)
            {
                Program.Log("Lyrics: " + ex.Message);
                result = new Lyrics { State = Lyrics.Kind.Error };
            }
            lock (gate) memory[key] = result;
        }

        // kind: synced, plain, instrumental or none. Throws when the service cannot be reached.
        static void Fetch(string title, string artist, string album, int duration, out string kind, out string text)
        {
            var names = new List<KeyValuePair<string, string>>(); // track, artist ("" = any)
            string by = CleanArtist(artist), main = Segments(title)[0];
            int dash = main.IndexOf(" - ", StringComparison.Ordinal);
            if (dash < 0) AddName(names, main, by);
            else
            {
                // Video titles read "Artist - Song" or "Song - Film", with the uploader as the artist.
                string before = main.Substring(0, dash), after = main.Substring(dash + 3);
                AddName(names, main, by);
                AddName(names, after, CleanArtist(before));
                AddName(names, before, by);
                AddName(names, before, "");
                AddName(names, after, "");
            }
            if (names.Count > 0) AddName(names, names[0].Key, "");

            var found = new Finder(title + " " + artist + " " + album, duration);
            Exception failed = null;
            if (names.Count > 0 && by.Length > 0 && duration > 0)
                try
                {
                    var exact = Ask(Api + "get?track_name=" + Q(names[0].Key) + "&artist_name=" + Q(by) + (album.Length > 0 ? "&album_name=" + Q(album) : "") + "&duration=" + duration) as Dictionary<string, object>;
                    if (exact != null) found.Offer(exact, names[0].Key);
                }
                catch (Exception ex) { failed = ex; }
            foreach (var n in names)
            {
                if (found.Sure) break;
                try
                {
                    var list = Ask(Api + "search?track_name=" + Q(n.Key) + (n.Value.Length > 0 ? "&artist_name=" + Q(n.Value) : "")) as object[];
                    if (list == null) continue;
                    foreach (object o in list) { var d = o as Dictionary<string, object>; if (d != null) found.Offer(d, n.Key); }
                }
                catch (Exception ex) { failed = ex; }
            }
            if (found.Kind == null && failed != null) throw failed; // not "none": try again later
            kind = found.Kind ?? "none"; text = found.Text ?? "";
        }

        // The best answer so far. It must carry the song's name; one whose singer or film also shows up in what the
        // player reports comes first, then timed lyrics of the same length, then the closest length.
        sealed class Finder
        {
            public string Kind, Text;
            public bool Sure; // right singer or film, and timed: no need to ask further
            double best = double.MaxValue;
            readonly HashSet<string> context;
            readonly int duration;
            public Finder(string reported, int duration) { context = Words(reported); this.duration = duration; }

            public void Offer(Dictionary<string, object> d, string name)
            {
                string theirs = Str(d, "trackName");
                string a = Plain(CleanName(theirs)), b = Plain(name);
                if (b.Length == 0 || !(a == b || a.StartsWith(b + " ") || b.StartsWith(a + " "))) return;
                object len;
                bool hasLength = duration > 0 && d.TryGetValue("duration", out len) && len != null;
                double off = hasLength ? Math.Abs(Convert.ToDouble(d["duration"], CultureInfo.InvariantCulture) - duration) : 0;
                var songWords = Words(name);
                var singer = Words(Str(d, "artistName")); singer.ExceptWith(songWords);
                var film = Words(Str(d, "albumName") + " " + theirs); film.ExceptWith(songWords);
                bool bySinger = singer.Overlaps(context), byFilm = film.Overlaps(context);
                // A video runs longer or shorter than the record, so a known singer or film allows more difference.
                if (!(hasLength && off <= 3) && !((bySinger || byFilm) && off <= 60)) return;
                string synced = Str(d, "syncedLyrics"), plain = Str(d, "plainLyrics");
                bool timed = synced.Length > 0 && hasLength && off <= 3;
                if (plain.Length == 0) plain = Regex.Replace(synced, @"\[[\d:\.]+\] ?", "");
                object inst;
                bool none = d.TryGetValue("instrumental", out inst) && inst is bool && (bool)inst;
                if (!timed && plain.Length == 0 && !none) return;
                double score = (bySinger || byFilm ? 0 : 5000) + (timed ? 0 : plain.Length > 0 ? 1000 : 2000) + off - (bySinger && byFilm ? 0.5 : 0);
                if (score >= best) return;
                best = score;
                Kind = timed ? "synced" : plain.Length > 0 ? "plain" : "instrumental";
                Text = timed ? synced : plain;
                Sure = timed && (bySinger || byFilm);
            }
        }

        static void AddName(List<KeyValuePair<string, string>> list, string track, string artist)
        {
            var n = new KeyValuePair<string, string>(CleanName(track), artist);
            if (n.Key.Length > 0 && !list.Contains(n)) list.Add(n);
        }

        static object Ask(string url)
        {
            try
            {
                var js = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
                return js.DeserializeObject(Encoding.UTF8.GetString(Web.Get(url)));
            }
            catch (WebException ex)
            {
                var res = ex.Response as HttpWebResponse;
                if (res != null && (res.StatusCode == HttpStatusCode.NotFound || res.StatusCode == HttpStatusCode.BadRequest)) return null;
                throw;
            }
        }

        static string Q(string s) { return Uri.EscapeDataString(s.Length > 200 ? s.Substring(0, 200) : s); }
        static string Str(Dictionary<string, object> d, string key) { object v; return d.TryGetValue(key, out v) && v is string ? (string)v : ""; }

        // "Song Official Video | Film | Singer": the parts between bars; the first names the song.
        static string[] Segments(string title)
        {
            var parts = new List<string>();
            foreach (string p in title.Split('|', '\uFF5C'))
                if (CleanName(p).Length > 0) parts.Add(p.Trim());
            if (parts.Count == 0) parts.Add(title);
            return parts.ToArray();
        }

        const string Noise = "official|video|audio|lyrics?|lyrical|visuali[sz]er|remaster(?:ed)?|remix|hd|4k|mv|full|song|music|teaser|trailer|promo";

        // The song's own name: without bracketed tags, "feat." and trailing "Official Video" and the like.
        static string CleanName(string s)
        {
            const RegexOptions i = RegexOptions.IgnoreCase;
            string t = Regex.Replace(s, @"\s*[\(\[\{][^\)\]\}]*\b(" + Noise + @"|from|feat|ft|featuring|version|edit|mix)\b[^\)\]\}]*[\)\]\}]", "", i);
            t = Regex.Replace(t, @"\s+(feat\.?|ft\.|featuring)\s.*?(?=\s-\s|$)", "", i);
            t = Regex.Replace(t, @"^\s*(lyrical|lyric video|full video|full song|video|audio)\s*[:\-]\s*", "", i);
            // Only a tail that says video, audio, lyrics or official is a tag ("Love Song" keeps its name).
            t = Regex.Replace(t, @"[\s\-:]+(?:(?:" + Noise + @")\b\s*)*\b(?:official|video|audio|lyrical|lyrics|visuali[sz]er)\b(?:\s*\b(?:" + Noise + @")\b)*\s*$", "", i);
            return t.Trim(' ', '-', ':', '"', '\'', '\u2013', '\u2014', '\u201C', '\u201D');
        }

        static string CleanArtist(string s) { return Regex.Replace(s, @"(\s*-\s*Topic|VEVO|\s+Official)\s*$", "", RegexOptions.IgnoreCase).Trim(); }

        // Lower case words only; doubled letters count once ("Daagdi Chaawl" and "Dagdi Chawl" are one film).
        static string Plain(string s)
        {
            string t = Regex.Replace(s.ToLowerInvariant(), @"[^\p{L}\p{M}\p{N}]+", " ");
            return Regex.Replace(t, @"([a-z])\1+", "$1").Trim();
        }

        // Words that say nothing about which song it is.
        static HashSet<string> common;

        static HashSet<string> Words(string s)
        {
            if (common == null) common = new HashSet<string>(Plain("the and feat from with official video audio music song songs lyric lyrics lyrical movie film new latest hit hits original motion picture soundtrack single records series version full romantic marathi hindi punjabi tamil telugu english bollywood love").Split(' '));
            var set = new HashSet<string>();
            foreach (string w in Plain(s).Split(' ')) if (w.Length >= 3 && !common.Contains(w)) set.Add(w);
            return set;
        }

        // The cleaned song name, for the "none found" note.
        public static string NameOf(string title) { string n = CleanName(Segments(title ?? "")[0]); return n.Length > 0 ? n : title; }

        static Lyrics Build(string kind, string text)
        {
            if (kind == "instrumental") return new Lyrics { State = Lyrics.Kind.Instrumental };
            if (kind == "synced")
            {
                LyricLine[] timed = ParseLrc(text);
                if (timed.Length > 0) return new Lyrics { State = Lyrics.Kind.Synced, Lines = timed };
            }
            if (kind == "plain" && text.Trim().Length > 0)
            {
                var lines = new List<LyricLine>();
                foreach (string raw in text.Trim().Split('\n')) lines.Add(new LyricLine { Text = raw.Trim() });
                return new Lyrics { State = Lyrics.Kind.Plain, Lines = lines.ToArray() };
            }
            return new Lyrics { State = Lyrics.Kind.None };
        }

        // "[01:02.34] words"; one line may carry several time tags.
        static LyricLine[] ParseLrc(string lrc)
        {
            var list = new List<LyricLine>();
            var tag = new Regex(@"\G\s*\[(\d{1,3}):(\d{1,2}(?:[\.:]\d{1,3})?)\]");
            foreach (string raw in lrc.Split('\n'))
            {
                var times = new List<double>();
                int at = 0;
                for (Match m = tag.Match(raw); m.Success; m = tag.Match(raw, at))
                {
                    times.Add(int.Parse(m.Groups[1].Value) * 60 + double.Parse(m.Groups[2].Value.Replace(':', '.'), CultureInfo.InvariantCulture));
                    at = m.Index + m.Length;
                }
                if (times.Count == 0) continue;
                string words = raw.Substring(at).Trim();
                foreach (double time in times) list.Add(new LyricLine { Time = time, Text = words });
            }
            list.Sort((a, b) => a.Time.CompareTo(b.Time));
            return list.ToArray();
        }

        // First line: the kind; the rest: the lyrics.
        static Lyrics ReadCache(string file)
        {
            try
            {
                if (!File.Exists(file)) return null;
                string all = File.ReadAllText(file, Encoding.UTF8);
                int nl = all.IndexOf('\n');
                string kind = nl < 0 ? all : all.Substring(0, nl);
                DateTime written = File.GetLastWriteTimeUtc(file);
                if (kind == "none" && (DateTime.UtcNow - written).TotalDays > NoneDays) return null;
                Lyrics l = Build(kind, nl < 0 ? "" : all.Substring(nl + 1));
                if (kind == "none") l.At = written;
                return l;
            }
            catch { return null; }
        }

        static void WriteCache(string file, string kind, string text)
        {
            try { Directory.CreateDirectory(Dir); File.WriteAllText(file, kind + "\n" + text, new UTF8Encoding(false)); }
            catch (Exception ex) { Program.Log("Lyrics cache: " + ex.Message); }
        }

        static string Hash(string s)
        {
            using (var sha = SHA1.Create()) return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(s))).Replace("-", "").ToLowerInvariant();
        }
    }
}
