// Sender pictures on chat and mail notifications: a round avatar with the app's icon on its corner.
// The picture is the one the toast itself names (appLogoOverride): a local file, or a web picture that Windows has already
// downloaded for its own banner. MacDock downloads nothing. Without a picture, an initials avatar is drawn.
// Settings (dock.txt): island-sender-photos, island-initials-avatar.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace MacDock
{
    static class ChatAvatars
    {
        const int Side = 128, MaxFiles = 200, MaxDays = 60;

        static readonly string Dir = Path.Combine(AppPaths.DataDir, "avatars");
        static readonly string Downloaded = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Notifications\wpnidm");

        // Raised (any thread) when a picture has been found.
        public static Action Ready;

        // ---------- who sent it ----------

        // Word looked for in the app name, app id or a web toast's site line; the name the cache files it under.
        static readonly string[][] Services =
        {
            new[] { "whatsapp", "whatsapp" }, new[] { "telegram", "telegram" }, new[] { "unigram", "telegram" },
            new[] { "messenger", "messenger" }, new[] { "instagram", "instagram" }, new[] { "discord", "discord" },
            new[] { "signal", "signal" }, new[] { "msteams", "teams" }, new[] { "microsoft teams", "teams" }, new[] { "teams.", "teams" },
            new[] { "slack", "slack" }, new[] { "skype", "skype" }, new[] { "beeper", "beeper" }, new[] { "chat.google", "googlechat" },
            new[] { "outlook", "mail" }, new[] { "windowscommunicationsapps", "mail" }, new[] { "thunderbird", "mail" }, new[] { "mail.google", "mail" }
        };

        public static string Service(NotificationInfo n)
        {
            string app = (n.App ?? "").Trim().ToLowerInvariant();
            if (app == "teams" || app == "mail") return app;
            string hay = app + "\n" + (n.AppId ?? "").ToLowerInvariant() + "\n" + (n.Attribution ?? "").ToLowerInvariant();
            foreach (string[] s in Services) if (hay.Contains(s[0])) return s[1];
            return null;
        }

        // The app talking about itself (downloads, saves, updates), not a person.
        static readonly Regex SystemTitle = new Regex(
            @"^(saved|saving|download(s|ed|ing)?|upload(s|ed|ing)?|updat(e|es|ed|ing)|sync(ed|ing)?|backup|backing up|install(ed|ing)?|couldn.t|failed|sign(ed)? (in|out)|you (have|may have)|\d+ (new )?(messages?|notifications?|files?|emails?))\b",
            RegexOptions.IgnoreCase);

        // "Sender @ Group", "Sender (Group)" and "Group: Sender" split into who and where.
        public static void Parse(string title, out string sender, out string group)
        {
            string t = Regex.Replace(title ?? "", "[‎‏‪-‮⁦-⁩]", "").Trim();
            t = Regex.Replace(t, @"^\(\d+\)\s*|\s*\(\d+( new)?( messages?)?\)$", "", RegexOptions.IgnoreCase);
            t = Regex.Replace(t, @"^(new )?message from\s+", "", RegexOptions.IgnoreCase).TrimStart('~', ' ');
            sender = t; group = null;
            Match m;
            if ((m = Regex.Match(t, @"^(.+?)\s+@\s+(.+)$")).Success) { sender = m.Groups[1].Value; group = m.Groups[2].Value; }
            else if ((m = Regex.Match(t, @"^(.+?)\s*\(([^()]+)\)$")).Success) { sender = m.Groups[1].Value; group = m.Groups[2].Value; }
            else if ((m = Regex.Match(t, @"^([^:]+):\s+(.+)$")).Success) { group = m.Groups[1].Value; sender = m.Groups[2].Value; }
            sender = sender.Trim().TrimStart('~', ' ');
        }

        static bool FromPerson(NotificationInfo n, string service, out string sender, out string group)
        {
            sender = group = null;
            if (service == null) return false;
            string title = (n.Title ?? "").Trim();
            if (title.Length == 0 || SystemTitle.IsMatch(title)) return false;
            if (title.Equals((n.App ?? "").Trim(), StringComparison.OrdinalIgnoreCase) || title.Equals(service, StringComparison.OrdinalIgnoreCase)) return false;
            Parse(title, out sender, out group);
            return sender.Length > 0;
        }

        // ---------- the picture the toast names ----------

        public static void FromPayload(string payload, NotificationInfo n)
        {
            Match a = Regex.Match(payload, @"<text\b[^>]*placement\s*=\s*[""']attribution[""'][^>]*>(.*?)</text>", RegexOptions.Singleline);
            if (a.Success) n.Attribution = WebUtility.HtmlDecode(a.Groups[1].Value).Trim();
            foreach (Match m in Regex.Matches(payload, @"<image\b[^>]*>"))
            {
                if (m.Value.IndexOf("appLogoOverride", StringComparison.OrdinalIgnoreCase) < 0) continue;
                Match s = Regex.Match(m.Value, @"\bsrc\s*=\s*[""']([^""']*)[""']");
                if (s.Success) n.Logo = WebUtility.HtmlDecode(s.Groups[1].Value);
            }
        }

        static string LocalPath(string src, string appId)
        {
            if (src.StartsWith("ms-appdata:///", StringComparison.OrdinalIgnoreCase))
            {
                int bang = (appId ?? "").IndexOf('!');
                string[] p = src.Substring(14).Split(new[] { '/' }, 2);
                if (bang < 1 || p.Length < 2) return null;
                string folder = p[0].Equals("local", StringComparison.OrdinalIgnoreCase) ? "LocalState" : p[0].Equals("temp", StringComparison.OrdinalIgnoreCase) ? "TempState" : "RoamingState";
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", appId.Substring(0, bang), folder, Uri.UnescapeDataString(p[1]).Replace('/', '\\'));
            }
            if (src.StartsWith("file:///", StringComparison.OrdinalIgnoreCase)) src = Uri.UnescapeDataString(src.Substring(8));
            src = src.Replace('/', '\\');
            return Regex.IsMatch(src, @"^[A-Za-z]:\\") ? src : null; // drive paths only: no network shares
        }

        static readonly HashSet<long> asked = new HashSet<long>();
        static readonly List<KeyValuePair<DateTime, string>> webToasts = new List<KeyValuePair<DateTime, string>>();
        static int version; // bumps when a picture is saved, so drawn avatars are made again
        static bool cleaned;

        // Saves the sender's picture, if this toast has one, on a worker thread (apps delete their temporary files soon).
        public static void Fetch(NotificationInfo n)
        {
            if (!SetCfg.GetBool("island-sender-photos", true)) return;
            string sender, group, service = Service(n);
            if (n.Logo == null || !FromPerson(n, service, out sender, out group)) return;
            bool web = n.Logo.StartsWith("http", StringComparison.OrdinalIgnoreCase);
            lock (asked)
            {
                if (!asked.Add(n.Id)) return;
                if (web) webToasts.Add(new KeyValuePair<DateTime, string>(n.Time, n.Logo));
            }
            string target = FileFor(service, sender, group), src = n.Logo, appId = n.AppId;
            DateTime time = n.Time;
            ThreadPool.QueueUserWorkItem(o =>
            {
                // Windows may still be writing the picture when the toast is first seen.
                foreach (int wait in new[] { 0, 700, 2000, 5000 })
                {
                    Thread.Sleep(wait);
                    try
                    {
                        string path = web ? FindDownloaded(src, time) : LocalPath(src, appId);
                        if (path == null || !Save(path, target)) continue;
                        Interlocked.Increment(ref version);
                        var ready = Ready;
                        if (ready != null) ready();
                        return;
                    }
                    catch (Exception ex) { Program.Log(ex); return; }
                }
            });
        }

        // Windows keeps its downloaded toast pictures under hashed names, so the match is by time and size. Anything
        // ambiguous (two web pictures at once, or two different files) is skipped: better initials than the wrong face.
        static string FindDownloaded(string url, DateTime time)
        {
            lock (asked) if (webToasts.Any(t => t.Value != url && Math.Abs((t.Key - time).TotalSeconds) < 15)) return null;
            if (!Directory.Exists(Downloaded)) return null;
            Match size = Regex.Match(url, @"s(\d{2,4})x\1(?!\d)");
            var found = new List<string>();
            var contents = new HashSet<string>();
            foreach (FileInfo f in new DirectoryInfo(Downloaded).GetFiles())
            {
                double after = (f.CreationTime - time).TotalSeconds;
                if (after < -10 || after > 15 || f.Length == 0 || f.Length > 512 * 1024) continue;
                byte[] bytes = File.ReadAllBytes(f.FullName);
                try
                {
                    using (var ms = new MemoryStream(bytes))
                    using (Image im = Image.FromStream(ms))
                        if (Math.Abs(im.Width - im.Height) > 2 || im.Width > 640 || (size.Success && im.Width != int.Parse(size.Groups[1].Value))) continue;
                }
                catch (ArgumentException) { continue; }
                found.Add(f.FullName);
                contents.Add(Convert.ToBase64String(bytes));
            }
            return contents.Count == 1 ? found[0] : null;
        }

        // ---------- disk cache ----------

        static string FileFor(string service, string sender, string group)
        {
            ulong h = 14695981039346656037UL;
            foreach (byte b in Encoding.UTF8.GetBytes((service + "|" + sender + "|" + group).ToLowerInvariant())) h = unchecked((h ^ b) * 1099511628211UL);
            return Path.Combine(Dir, h.ToString("x16") + ".png");
        }

        static bool Save(string source, string target)
        {
            var info = new FileInfo(source);
            if (!info.Exists || info.Length == 0 || info.Length > 5 * 1024 * 1024) return false;
            try
            {
                using (var ms = new MemoryStream(File.ReadAllBytes(source)))
                using (Image full = Image.FromStream(ms))
                using (var small = new Bitmap(Side, Side, PixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(small))
                    using (var attrs = new ImageAttributes())
                    {
                        attrs.SetWrapMode(WrapMode.TileFlipXY);
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        int s = Math.Min(full.Width, full.Height);
                        g.DrawImage(full, new Rectangle(0, 0, Side, Side), (full.Width - s) / 2, (full.Height - s) / 2, s, s, GraphicsUnit.Pixel, attrs);
                    }
                    Directory.CreateDirectory(Dir);
                    lock (asked) small.Save(target, ImageFormat.Png);
                }
            }
            catch (ArgumentException) { return false; } // not a picture, or only half written
            catch (IOException) { return false; }
            Clean();
            return true;
        }

        // Drops pictures unused for two months, and the oldest beyond the limit (at most a few megabytes in all).
        static void Clean()
        {
            try
            {
                if (!Directory.Exists(Dir)) return;
                int i = 0;
                foreach (FileInfo f in new DirectoryInfo(Dir).GetFiles("*.png").OrderByDescending(f => f.LastWriteTimeUtc))
                    if (++i > MaxFiles || (DateTime.UtcNow - f.LastWriteTimeUtc).TotalDays > MaxDays) f.Delete();
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        static Bitmap Cached(string file)
        {
            try
            {
                if (!File.Exists(file)) return null;
                Bitmap b;
                lock (asked)
                    using (var ms = new MemoryStream(File.ReadAllBytes(file)))
                    using (var loaded = new Bitmap(ms)) b = new Bitmap(loaded);
                if ((DateTime.UtcNow - File.GetLastWriteTimeUtc(file)).TotalDays > 1) File.SetLastWriteTimeUtc(file, DateTime.UtcNow); // still in use
                return b;
            }
            catch (Exception ex) { Program.Log(ex); return null; }
        }

        // ---------- drawing (UI thread) ----------

        static readonly Dictionary<string, Bitmap> drawn = new Dictionary<string, Bitmap>();

        // The avatar to show instead of the app icon, or null to keep the app icon.
        public static Bitmap For(NotificationInfo n, Bitmap appIcon)
        {
            bool photos = SetCfg.GetBool("island-sender-photos", true), initials = SetCfg.GetBool("island-initials-avatar", true);
            string sender, group, service = Service(n);
            if ((!photos && !initials) || !FromPerson(n, service, out sender, out group)) return null;
            if (!cleaned) { cleaned = true; ThreadPool.QueueUserWorkItem(o => Clean()); }
            Fetch(n);
            string key = n.Id + "|" + n.Title + "|" + n.AppId + "|" + photos + initials + version;
            Bitmap b;
            if (drawn.TryGetValue(key, out b)) return b;
            Bitmap photo = photos ? Cached(FileFor(service, sender, group)) : null;
            if (photo != null || initials) b = Compose(photo, sender, appIcon);
            if (photo != null) photo.Dispose();
            if (drawn.Count >= 60) drawn.Clear(); // not disposed: a view may still be drawing one
            drawn[key] = b;
            return b;
        }

        static readonly int[][] Tints =
        {
            new[] { 0x6CB8FF, 0x0A6CFF }, new[] { 0x6FE08A, 0x1FA64A }, new[] { 0xFFC061, 0xFF7A1A }, new[] { 0xFF8FA8, 0xF0336B },
            new[] { 0xCE9BFF, 0x8A3FE0 }, new[] { 0x7FE3EA, 0x1697B0 }, new[] { 0xFF9188, 0xE5392E }, new[] { 0x9EA2FF, 0x4B4FD6 }
        };

        public static string Initials(string name)
        {
            var letters = new List<string>();
            foreach (string word in (name ?? "").Split(new[] { ' ', '.', '_', '-' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int i = 0;
                while (i < word.Length && !char.IsLetter(word[i])) i++;
                if (i < word.Length) letters.Add(char.ToUpperInvariant(word[i]).ToString());
            }
            if (letters.Count == 0) return "";
            return letters.Count == 1 ? letters[0] : letters[0] + letters[letters.Count - 1];
        }

        // The picture (or initials on a colour picked from the name) in a circle, the app icon on its lower right corner.
        public static Bitmap Compose(Bitmap photo, string sender, Bitmap appIcon)
        {
            var result = new Bitmap(Side, Side, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(result))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                var circle = new RectangleF(0, 0, Side - 6, Side - 6);
                if (photo != null)
                    using (var brush = new TextureBrush(photo, WrapMode.TileFlipXY))
                    {
                        brush.ScaleTransform(circle.Width / photo.Width, circle.Height / photo.Height);
                        g.FillEllipse(brush, circle);
                    }
                else
                {
                    uint h = 2166136261;
                    foreach (char c in (sender ?? "").ToLowerInvariant()) h = unchecked((h ^ c) * 16777619);
                    int[] t = Tints[h % (uint)Tints.Length];
                    using (var fill = new LinearGradientBrush(new RectangleF(0, -1, Side, Side), Color.FromArgb(unchecked((int)0xFF000000) | t[0]), Color.FromArgb(unchecked((int)0xFF000000) | t[1]), 90f))
                        g.FillEllipse(fill, circle);
                    string text = Initials(sender);
                    if (text.Length == 0) // a phone number or an emoji name: the person symbol
                    {
                        GraphicsState saved = g.Save();
                        using (var clip = new GraphicsPath()) { clip.AddEllipse(circle); g.SetClip(clip); }
                        g.FillEllipse(Brushes.White, circle.Width / 2 - 21, 26, 42, 42);
                        g.FillEllipse(Brushes.White, circle.Width / 2 - 40, 76, 80, 66);
                        g.Restore(saved);
                    }
                    else
                    {
                        Font face = Typography.FontFor(Typography.Text(10f, Weight.Semibold), text);
                        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                        using (var font = new Font(face.FontFamily, 46f, face.Style, GraphicsUnit.Pixel))
                        using (var mid = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip })
                            g.DrawStringAA(text, font, Brushes.White, new RectangleF(0, 2, circle.Width, circle.Height), mid);
                    }
                }
                if (appIcon != null)
                {
                    var badge = new RectangleF(Side - 56, Side - 56, 56, 56);
                    // A clear gap between the badge and the avatar.
                    g.CompositingMode = CompositingMode.SourceCopy;
                    using (var gap = Layered.RoundedRect(RectangleF.Inflate(badge, -1, -1), 17))
                        g.FillPath(Brushes.Transparent, gap);
                    g.CompositingMode = CompositingMode.SourceOver;
                    g.DrawImage(appIcon, RectangleF.Inflate(badge, -3, -3));
                }
            }
            return result;
        }
    }
}
