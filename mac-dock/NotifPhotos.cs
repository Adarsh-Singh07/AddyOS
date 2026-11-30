// Pictures in notifications. Windows only passes on what the toast itself carries: a local image (inline or hero) gets a
// thumbnail; a chat app that sends just the word "Photo" (WhatsApp does) gets a photo glyph. Nothing is downloaded.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;

namespace MacDock
{
    static class NotifPhotos
    {
        // The toast's content picture as a local path, or null. The sender's avatar (appLogoOverride) is not one,
        // and web or network sources are left alone.
        public static string FromPayload(string payload)
        {
            foreach (Match m in Regex.Matches(payload, @"<image\b[^>]*>"))
            {
                if (m.Value.IndexOf("appLogoOverride", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                Match s = Regex.Match(m.Value, @"\bsrc\s*=\s*[""']([^""']*)[""']");
                if (!s.Success) continue;
                string src = WebUtility.HtmlDecode(s.Groups[1].Value);
                if (src.StartsWith("file:///", StringComparison.OrdinalIgnoreCase)) src = Uri.UnescapeDataString(src.Substring(8));
                src = src.Replace('/', '\\');
                if (Regex.IsMatch(src, @"^[A-Za-z]:\\")) return src;
            }
            return null;
        }

        public static bool IsPhotoOnly(NotificationInfo n)
        {
            return n.Image == null && n.Body != null && Regex.IsMatch(n.Body.Trim(), "^(📷\\s*)?Photo$");
        }

        static readonly Dictionary<string, Bitmap> cache = new Dictionary<string, Bitmap>(); // null: loading or unreadable
        static readonly HashSet<string> loading = new HashSet<string>();

        public static bool Loading(string path) { lock (cache) return loading.Contains(path); }

        // The picture if it is ready. The first request reads it on a worker thread, then calls "ready".
        public static Bitmap Get(string path, Action ready)
        {
            if (path == null) return null;
            lock (cache)
            {
                Bitmap b;
                if (cache.TryGetValue(path, out b)) return b;
                if (cache.Count >= 24) cache.Clear(); // not disposed: a view may still be drawing one
                cache[path] = null;
                loading.Add(path);
            }
            System.Threading.ThreadPool.QueueUserWorkItem(o =>
            {
                Bitmap small = Load(path);
                lock (cache) { cache[path] = small; loading.Remove(path); }
                if (small != null && ready != null) try { ready(); } catch (InvalidOperationException) { }
            });
            return null;
        }

        static Bitmap Load(string path)
        {
            try
            {
                var file = new FileInfo(path);
                if (!file.Exists || file.Length > 20 * 1024 * 1024) return null;
                using (var stream = new MemoryStream(File.ReadAllBytes(path)))
                using (Image full = Image.FromStream(stream))
                {
                    float k = Math.Min(1f, 800f / Math.Max(full.Width, full.Height));
                    var small = new Bitmap(Math.Max(1, (int)(full.Width * k)), Math.Max(1, (int)(full.Height * k)), PixelFormat.Format32bppPArgb);
                    using (Graphics g = Graphics.FromImage(small))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.DrawImage(full, 0, 0, small.Width, small.Height);
                    }
                    return small;
                }
            }
            catch { return null; }
        }

        // Fills a rounded rectangle with the picture, cropped to cover it.
        public static void Draw(Graphics g, Bitmap b, RectangleF r, float radius, int alpha)
        {
            float k = Math.Max(r.Width / b.Width, r.Height / b.Height);
            using (var attrs = new ImageAttributes())
            {
                attrs.SetColorMatrix(new ColorMatrix { Matrix33 = alpha / 255f });
                using (var brush = new TextureBrush(b, new Rectangle(0, 0, b.Width, b.Height), attrs))
                using (var path = Layered.RoundedRect(r, radius))
                {
                    brush.TranslateTransform(r.Left + (r.Width - b.Width * k) / 2, r.Top + (r.Height - b.Height * k) / 2);
                    brush.ScaleTransform(k, k);
                    g.FillPath(brush, path);
                }
            }
        }
    }
}
