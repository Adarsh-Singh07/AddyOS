// Finds macOS-style icons on macosicons.com for apps the built-in pack doesn't cover (Brave, Discord, VS Code...).
//
// Requires a free API key from https://macosicons.com/developers (stored DPAPI-encrypted in secrets.dat via Settings > Icons,
// or via MACOSICONS_API_KEY). Downloaded icons are cached under %APPDATA%\AddyOS\icon-cache\ and copied to icons\.
// Falls back gracefully to bundled/default Windows icons when no key is configured.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace AddyOS
{
    static class IconFetcher
    {
        const string SearchUrl = "https://api.macosicons.com/api/v1/search";
        const int MaxPerRun = 20;
        const int MaxIconBytes = 6 * 1024 * 1024;

        static readonly string IconsDir = AppPaths.IconsDir;
        static readonly string CacheDir = Path.Combine(AppPaths.DataDir, "icon-cache");
        static readonly string CheckedFile = Path.Combine(CacheDir, "_checked.txt");
        static readonly string CreditsFile = Path.Combine(IconsDir, "credits.txt");

        static bool running;

        public static string CacheFolder { get { return CacheDir; } }

        static string ApiKey()
        {
            string env = Environment.GetEnvironmentVariable("MACOSICONS_API_KEY");
            if (!string.IsNullOrWhiteSpace(env)) return env.Trim();
            string stored = SecretsStore.Get(SecretsStore.MacOsIconsApiKey);
            return string.IsNullOrWhiteSpace(stored) ? null : stored.Trim();
        }

        public static bool HasKey()
        {
            return !string.IsNullOrEmpty(ApiKey());
        }

        // Validates a macosicons.com API key asynchronously without saving or modifying cache.
        public static void TestKey(string candidateKey, Action<bool, string> done)
        {
            if (done == null) return;
            string key = string.IsNullOrWhiteSpace(candidateKey) ? ApiKey() : candidateKey.Trim();
            if (string.IsNullOrEmpty(key))
            {
                done(false, "Enter or paste a macosicons.com API key first.");
                return;
            }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }
                try
                {
                    string json = new JavaScriptSerializer().Serialize(new Dictionary<string, object> { { "query", "safari" } });
                    var request = (HttpWebRequest)WebRequest.Create(SearchUrl);
                    request.Method = "POST";
                    request.ContentType = "application/json";
                    request.Headers["x-api-key"] = key;
                    request.UserAgent = "AddyOS";
                    request.Timeout = 12000;
                    byte[] body = Encoding.UTF8.GetBytes(json);
                    using (Stream s = request.GetRequestStream()) s.Write(body, 0, body.Length);
                    using (var response = (HttpWebResponse)request.GetResponse())
                    using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                    {
                        string reply = reader.ReadToEnd();
                        var root = new JavaScriptSerializer().DeserializeObject(reply) as Dictionary<string, object>;
                        if (root != null && root.ContainsKey("hits"))
                            done(true, "Key valid \u2014 macosicons.com API reachable.");
                        else
                            done(false, "Unexpected response from macosicons.com.");
                    }
                }
                catch (WebException ex)
                {
                    HttpWebResponse response = ex.Response as HttpWebResponse;
                    if (response != null)
                    {
                        int code = (int)response.StatusCode;
                        if (code == 401 || code == 403) { done(false, "API key rejected (HTTP " + code + ")."); return; }
                        if (code == 429) { done(true, "Key accepted (monthly rate limit HTTP 429 reached)."); return; }
                        done(false, "HTTP " + code + ": " + ex.Message);
                        return;
                    }
                    done(false, "Network error: " + ex.Message);
                }
                catch (Exception ex) { done(false, ex.Message); }
            });
        }

        // Zero-account icon engine: uses optional macosicons.com API key if present, otherwise tries clean public macOS/app
        // CDN icons and wraps any extracted 256px Windows app icon in a frosted-glass Apple squircle tile.
        public static void FindIcons(List<string> names)
        {
            if (running) return;

            string key = ApiKey();
            Directory.CreateDirectory(IconsDir);
            Directory.CreateDirectory(CacheDir);
            var alreadyChecked = string.IsNullOrEmpty(key) ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) : new HashSet<string>(ReadLines(CheckedFile), StringComparer.OrdinalIgnoreCase);
            List<string> todo = names
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(n => !File.Exists(Path.Combine(IconsDir, IconPack.FileName(n) + ".png")) && !alreadyChecked.Contains(n))
                .Take(MaxPerRun)
                .ToList();

            if (todo.Count == 0)
            {
                MacBox.Show("Every app in the Dock already has an icon, or was looked up before.\n(Delete %APPDATA%\\AddyOS\\icon-cache\\_checked.txt to regenerate.)",
                    "macOS icons", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            running = true;
            SynchronizationContext ui = SynchronizationContext.Current;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072 | (SecurityProtocolType)12288; } catch { }
                var found = new List<string>();
                var missing = new List<string>();
                string error = null;

                foreach (string name in todo)
                {
                    try
                    {
                        bool ok = false;
                        if (!string.IsNullOrEmpty(key)) ok = DownloadOrUseCache(key, name);
                        if (!ok) ok = TryPublicIconOrSquircle(name);
                        if (ok) found.Add(name);
                        else missing.Add(name);
                    }
                    catch (WebException ex)
                    {
                        HttpWebResponse response = ex.Response as HttpWebResponse;
                        if (response != null && ((int)response.StatusCode == 401 || (int)response.StatusCode == 429))
                        {
                            // Fall back gracefully to zero-account icon engine if optional API key fails.
                            if (TryPublicIconOrSquircle(name)) found.Add(name);
                            else missing.Add(name);
                            error = (int)response.StatusCode == 401 ? "Optional macosicons.com API key rejected (used local squircle fallback)."
                                : "macosicons.com rate limit reached (used local squircle fallback).";
                        }
                        else if (TryPublicIconOrSquircle(name)) found.Add(name);
                        else missing.Add(name);
                    }
                    catch (Exception ex) { error = ex.Message; break; }
                }

                try { if (!string.IsNullOrEmpty(key) && missing.Count > 0) File.AppendAllLines(CheckedFile, missing); } catch { }

                Action finish = () =>
                {
                    running = false;
                    if (found.Count > 0)
                    {
                        IconPack.Reset(); MissionControl.ResetIcons();
                        if (DockForm.Instance != null) DockForm.Instance.RefreshIcons();
                    }
                    string text = (found.Count > 0 ? "Updated macOS squircle icons for: " + string.Join(", ", found) + "." : "No new icons were added.")
                        + (missing.Count > 0 ? "\nUnresolved: " + string.Join(", ", missing) + "." : "")
                        + (error != null ? "\n" + error : "");
                    MacBox.Show(text.Trim(), "Zero-Account Icon Engine", MessageBoxButtons.OK, MessageBoxIcon.Information);
                };
                if (ui != null) ui.Post(__ => finish(), null); else finish();
            });
        }

        static bool TryPublicIconOrSquircle(string name)
        {
            string safe = IconPack.FileName(name);
            string cachedPng = Path.Combine(CacheDir, safe + ".png");
            string iconDest = Path.Combine(IconsDir, safe + ".png");
            if (File.Exists(cachedPng) && IsValidPng(File.ReadAllBytes(cachedPng)))
            {
                File.Copy(cachedPng, iconDest, true);
                return true;
            }

            // 1. Try public zero-account icon CDN (homarr-labs dashboard-icons MIT/CC0)
            string slug = System.Text.RegularExpressions.Regex.Replace(name.ToLowerInvariant().Trim(), @"[^a-z0-9]+", "-").Trim('-');
            if (slug.Length > 1)
            {
                try
                {
                    using (var client = new WebClient())
                    {
                        client.Headers["User-Agent"] = "AddyOS";
                        byte[] png = client.DownloadData("https://cdn.jsdelivr.net/gh/homarr-labs/dashboard-icons/png/" + slug + ".png");
                        if (IsValidPng(png))
                        {
                            using (var ms = new MemoryStream(png))
                            using (var raw = new System.Drawing.Bitmap(ms))
                            using (var tile = BuildFrostedSquircle(raw, 256))
                            {
                                tile.Save(cachedPng, System.Drawing.Imaging.ImageFormat.Png);
                                File.Copy(cachedPng, iconDest, true);
                                return true;
                            }
                        }
                    }
                }
                catch { }
            }

            // 2. Local 256px Windows app icon wrapped into frosted-glass macOS squircle
            using (var raw = ExtractLocalAppIcon(name))
            {
                if (raw == null) return false;
                using (var tile = BuildFrostedSquircle(raw, 256))
                {
                    tile.Save(cachedPng, System.Drawing.Imaging.ImageFormat.Png);
                    File.Copy(cachedPng, iconDest, true);
                    return true;
                }
            }
        }

        static System.Drawing.Bitmap ExtractLocalAppIcon(string name)
        {
            try
            {
                if (DockForm.Instance != null)
                {
                    string target = DockForm.Instance.TargetForLabel(name);
                    if (!string.IsNullOrEmpty(target))
                    {
                        var bmp = ShellIcons.IsAppsFolderItem(target)
                            ? ShellIcons.Load(target, 256)
                            : (DockForm.LoadShellIcon(target, 0, 0) ?? ShellIcons.Load(target, 256));
                        if (bmp != null && !ShellIcons.IsBlank(bmp)) return bmp;
                        if (bmp != null) bmp.Dispose();
                    }
                }
                var listed = AppDirectory.Match(name);
                if (listed != null)
                {
                    var bmp = ShellIcons.Load(ShellIcons.AppsFolderPrefix + listed.Value.Value, 256);
                    if (bmp != null && !ShellIcons.IsBlank(bmp)) return bmp;
                    if (bmp != null) bmp.Dispose();
                }
            }
            catch { }
            return null;
        }

        public static System.Drawing.Bitmap BuildFrostedSquircle(System.Drawing.Bitmap raw, int size)
        {
            var bmp = new System.Drawing.Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                g.Clear(System.Drawing.Color.Transparent);

                var rect = new System.Drawing.RectangleF(2f, 2f, size - 4f, size - 4f);
                using (var path = Layered.RoundedRect(rect, size * 0.225f))
                using (var fill = new System.Drawing.Drawing2D.LinearGradientBrush(rect,
                    System.Drawing.Color.FromArgb(245, 56, 62, 78),
                    System.Drawing.Color.FromArgb(245, 24, 27, 36), 90f))
                using (var rim = new System.Drawing.Pen(System.Drawing.Color.FromArgb(135, 255, 255, 255), Math.Max(1.5f, size / 120f)))
                {
                    g.FillPath(fill, path);
                    g.DrawPath(rim, path);
                }

                float pad = size * 0.17f;
                g.DrawImage(raw, new System.Drawing.RectangleF(pad, pad, size - 2f * pad, size - 2f * pad));
            }
            return bmp;
        }

        static bool DownloadOrUseCache(string key, string name)
        {
            string safe = IconPack.FileName(name);
            string cachedPng = Path.Combine(CacheDir, safe + ".png");
            string iconDest = Path.Combine(IconsDir, safe + ".png");
            if (File.Exists(cachedPng) && IsValidPng(File.ReadAllBytes(cachedPng)))
            {
                File.Copy(cachedPng, iconDest, true);
                return true;
            }
            return Download(key, name, cachedPng, iconDest);
        }

        static bool IsValidPng(byte[] png)
        {
            return png != null && png.Length > 8 && png.Length <= MaxIconBytes
                && png[0] == 137 && png[1] == 80 && png[2] == 78 && png[3] == 71 && png[4] == 13 && png[5] == 10 && png[6] == 26 && png[7] == 10;
        }

        // Returns true if an icon was found and saved.
        static bool Download(string key, string name, string cachedPng, string iconDest)
        {
            string json = new JavaScriptSerializer().Serialize(new Dictionary<string, object> { { "query", name } });
            var request = (HttpWebRequest)WebRequest.Create(SearchUrl);
            request.Method = "POST";
            request.ContentType = "application/json";
            request.Headers["x-api-key"] = key;
            request.UserAgent = "AddyOS";
            request.Timeout = 20000;
            byte[] body = Encoding.UTF8.GetBytes(json);
            using (Stream s = request.GetRequestStream()) s.Write(body, 0, body.Length);

            string reply;
            using (var response = (HttpWebResponse)request.GetResponse())
            using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                reply = reader.ReadToEnd();

            var root = new JavaScriptSerializer().DeserializeObject(reply) as Dictionary<string, object>;
            object hitsObject;
            if (root == null || !root.TryGetValue("hits", out hitsObject)) return false;
            var hits = (hitsObject as IEnumerable ?? new object[0]).Cast<object>().OfType<Dictionary<string, object>>().ToList();

            Func<Dictionary<string, object>, string> nameOf = h => h.ContainsKey("appName") ? Convert.ToString(h["appName"]) : "";
            Func<Dictionary<string, object>, string, bool> flag = (h, k) => h.ContainsKey(k) && h[k] is bool && (bool)h[k];
            Func<Dictionary<string, object>, long> downloads = h => h.ContainsKey("downloads") ? Convert.ToInt64(h["downloads"]) : 0;

            List<Dictionary<string, object>> candidates = hits.Where(h => string.Equals(nameOf(h), name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (candidates.Count == 0)
                candidates = hits.Where(h => nameOf(h).IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0
                                          || (nameOf(h).Length > 2 && name.IndexOf(nameOf(h), StringComparison.OrdinalIgnoreCase) >= 0)).ToList();

            Dictionary<string, object> best = candidates
                .Where(h => h.ContainsKey("lowResPngUrl"))
                .OrderByDescending(h => flag(h, "isLiquidGlass"))
                .ThenBy(h => flag(h, "isDarkMode"))
                .ThenByDescending(h => flag(h, "isOfficial"))
                .ThenByDescending(downloads)
                .FirstOrDefault();
            if (best == null) return false;

            string url = Convert.ToString(best["lowResPngUrl"]);
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return false;

            byte[] png;
            using (var client = new WebClient())
            {
                client.Headers["User-Agent"] = "AddyOS";
                png = client.DownloadData(url);
            }

            if (!IsValidPng(png)) return false;

            File.WriteAllBytes(cachedPng, png);
            File.Copy(cachedPng, iconDest, true);

            Func<string, string> text = k => best.ContainsKey(k) && best[k] != null ? Convert.ToString(best[k]).Trim() : "";
            string credit = new[] { text("credit"), text("designedBy"), text("usersName") }.FirstOrDefault(s => s.Length > 0) ?? "unknown";
            string creditUrl = new[] { text("creditUrl"), text("designedByUrl") }.FirstOrDefault(s => s.Length > 0) ?? "";
            try { File.AppendAllText(CreditsFile, name + " | icon by " + credit + " | " + creditUrl + " | macosicons.com" + Environment.NewLine); } catch { }
            return true;
        }

        static IEnumerable<string> ReadLines(string path)
        {
            try { return File.Exists(path) ? File.ReadAllLines(path) : Enumerable.Empty<string>(); }
            catch { return Enumerable.Empty<string>(); }
        }
    }
}
