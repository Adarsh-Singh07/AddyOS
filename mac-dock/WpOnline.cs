// The online wallpaper gallery's data: Wikimedia Commons "featured pictures" (real, freely licensed photographs) through
// its public API, which needs no key. Used only while the gallery switch is on and only when the user presses Browse,
// More or Select; nothing runs in the background. HTTPS to wikimedia.org only.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace MacDock
{
    static class WpOnline
    {
        public sealed class Photo { public string File, Title, Author, Licence, LicenceUrl, Page, ThumbUrl; public Bitmap Thumb; }

        public static readonly string[] Topics = { "Landscapes", "Mountains", "Coasts", "Lakes", "Deserts", "Forests", "Night sky", "Cities at dusk" };
        static readonly string[] Words = { "landscape", "mountain", "coast", "lake", "desert", "forest", "night sky", "city dusk" };

        const string Api = "https://commons.wikimedia.org/w/api.php?action=query&format=json&prop=imageinfo";
        static HttpClient client;

        public static bool Wanted { get { return SetCfg.GetBool("wallpaper-online", false); } }

        static byte[] Get(string url)
        {
            Uri u = new Uri(url);
            if (!Wanted || u.Scheme != "https" || !u.Host.EndsWith(".wikimedia.org", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("not an allowed address: " + u.Host);
            if (client == null)
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                var c = new HttpClient { Timeout = TimeSpan.FromSeconds(60), MaxResponseContentBufferSize = 40 * 1024 * 1024 };
                c.DefaultRequestHeaders.UserAgent.ParseAdd("DesktopWallpaperGallery/1.0");
                client = c;
            }
            return client.GetByteArrayAsync(u).GetAwaiter().GetResult();
        }

        static IDictionary<string, object> Json(string url)
        {
            var s = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
            return (IDictionary<string, object>)s.DeserializeObject(System.Text.Encoding.UTF8.GetString(Get(url)));
        }

        static object Dig(object o, params string[] path)
        {
            foreach (string key in path)
            {
                var d = o as IDictionary<string, object>;
                if (d == null || !d.TryGetValue(key, out o)) return null;
            }
            return o;
        }

        static string Plain(object html)
        {
            string s = Regex.Replace(Convert.ToString(html) ?? "", "<[^>]+>", " ");
            return Regex.Replace(WebUtility.HtmlDecode(s), @"\s+", " ").Trim();
        }

        static IEnumerable<IDictionary<string, object>> Pages(IDictionary<string, object> reply)
        {
            var pages = Dig(reply, "query", "pages") as IDictionary<string, object>;
            if (pages == null) yield break;
            foreach (object p in pages.Values) yield return (IDictionary<string, object>)p;
        }

        // One page of results; next is where the following one starts (0: no more).
        public static List<Photo> Search(int topic, int offset, out int next)
        {
            string q = Words[topic] + " filetype:bitmap filew:>3839 -painting incategory:\"Featured pictures on Wikimedia Commons\"";
            var reply = Json(Api + "&iiprop=url|size|mime|extmetadata&iiurlwidth=640&generator=search&gsrnamespace=6&gsrlimit=30&gsroffset=" + offset + "&gsrsearch=" + Uri.EscapeDataString(q));
            next = Convert.ToInt32(Dig(reply, "continue", "gsroffset") ?? 0);
            var found = new List<KeyValuePair<int, Photo>>();
            foreach (var page in Pages(reply))
            {
                var list = Dig(page, "imageinfo") as IList;
                if (list == null || list.Count == 0) continue;
                object info = list[0];
                int w = Convert.ToInt32(Dig(info, "width") ?? 0), h = Convert.ToInt32(Dig(info, "height") ?? 0);
                // desktop shapes only
                if (Convert.ToString(Dig(info, "mime")) != "image/jpeg" || w < h * 1.3 || w > h * 2.4) continue;
                string file = Convert.ToString(Dig(page, "title"));
                var photo = new Photo
                {
                    File = file,
                    Title = Path.GetFileNameWithoutExtension(file.StartsWith("File:") ? file.Substring(5) : file),
                    Author = Plain(Dig(info, "extmetadata", "Artist", "value")),
                    Licence = Plain(Dig(info, "extmetadata", "LicenseShortName", "value")),
                    LicenceUrl = Convert.ToString(Dig(info, "extmetadata", "LicenseUrl", "value")),
                    Page = Convert.ToString(Dig(info, "descriptionurl")),
                    ThumbUrl = Convert.ToString(Dig(info, "thumburl"))
                };
                if (photo.Licence.Length == 0 || photo.ThumbUrl.Length == 0) continue; // no licence, no listing
                if (Regex.IsMatch(Plain(Dig(info, "extmetadata", "Categories", "value")), "painting|drawing|engraving|lithograph", RegexOptions.IgnoreCase)) continue; // photographs only
                if (photo.Author.Length == 0) photo.Author = "Unknown author";
                if (string.IsNullOrEmpty(photo.LicenceUrl)) photo.LicenceUrl = photo.Page;
                found.Add(new KeyValuePair<int, Photo>(Convert.ToInt32(Dig(page, "index") ?? 0), photo));
            }
            found.Sort((a, b) => a.Key.CompareTo(b.Key));
            return found.ConvertAll(p => p.Value);
        }

        public static void LoadThumb(Photo p)
        {
            using (var ms = new MemoryStream(Get(p.ThumbUrl)))
            using (var img = new Bitmap(ms)) p.Thumb = new Bitmap(img);
        }

        // Where the picture is kept once it has been downloaded.
        public static string PathFor(Photo p)
        {
            string name = Regex.Replace(p.Title, @"[^\w\- ]", "").Trim();
            if (name.Length > 60) name = name.Substring(0, 60).Trim();
            return Path.Combine(Wallpapers.OnlineDir, name + "-" + ((uint)p.File.GetHashCode()).ToString("x8") + ".jpg");
        }

        // Saves the 4K version (once) with its credit next to it and returns the file.
        public static string Download(Photo p)
        {
            string path = PathFor(p);
            if (File.Exists(path)) return path;
            var reply = Json(Api + "&iiprop=url&iiurlwidth=3840&titles=" + Uri.EscapeDataString(p.File));
            string url = null;
            foreach (var page in Pages(reply))
            {
                var list = Dig(page, "imageinfo") as IList;
                if (list != null && list.Count > 0) url = Convert.ToString(Dig(list[0], "thumburl") ?? Dig(list[0], "url"));
            }
            if (url == null) throw new InvalidDataException("no picture address");
            byte[] data = Get(url);
            using (var ms = new MemoryStream(data)) using (Image.FromStream(ms)) { } // really a picture
            Directory.CreateDirectory(Wallpapers.OnlineDir);
            File.WriteAllBytes(path + ".tmp", data);
            File.WriteAllText(Path.ChangeExtension(path, ".txt"), p.Title + "\r\nPhotographer: " + p.Author + "\r\nLicence: " + p.Licence + " " + p.LicenceUrl + "\r\nSource: " + p.Page + "\r\n");
            File.Move(path + ".tmp", path);
            return path;
        }
    }
}
