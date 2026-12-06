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

        // Looks up each name, caches in %APPDATA%\AddyOS\icon-cache\, and saves the best match as icons\<name>.png.
        public static void FindIcons(List<string> names)
        {
            if (running) return;

            string key = ApiKey();
            if (string.IsNullOrEmpty(key))
            {
                MacBox.Show(
                    "No macosicons.com API key is set, so AddyOS will continue using your bundled and default app icons.\n\n" +
                    "To fetch additional icons:\n" +
                    "1. Get a free API key at macosicons.com/developers.\n" +
                    "2. Paste it into Settings > Icons > macosicons.com API key (stored encrypted with Windows DPAPI).",
                    "macOS icons", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            Directory.CreateDirectory(IconsDir);
            Directory.CreateDirectory(CacheDir);
            var alreadyChecked = new HashSet<string>(ReadLines(CheckedFile), StringComparer.OrdinalIgnoreCase);
            List<string> todo = names
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(n => !File.Exists(Path.Combine(IconsDir, IconPack.FileName(n) + ".png")) && !alreadyChecked.Contains(n))
                .Take(MaxPerRun)
                .ToList();

            if (todo.Count == 0)
            {
                MacBox.Show("Every app in the Dock already has an icon, or was looked up before.\n(Delete %APPDATA%\\AddyOS\\icon-cache\\_checked.txt to search again.)",
                    "macOS icons", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            running = true;
            SynchronizationContext ui = SynchronizationContext.Current;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }
                var found = new List<string>();
                var missing = new List<string>();
                string error = null;

                foreach (string name in todo)
                {
                    try
                    {
                        if (DownloadOrUseCache(key, name)) found.Add(name);
                        else missing.Add(name);
                    }
                    catch (WebException ex)
                    {
                        HttpWebResponse response = ex.Response as HttpWebResponse;
                        error = response != null && (int)response.StatusCode == 401 ? "The macosicons.com API key was rejected."
                            : response != null && (int)response.StatusCode == 429 ? "The monthly macosicons.com request limit has been reached."
                            : ex.Message;
                        break;
                    }
                    catch (Exception ex) { error = ex.Message; break; }
                }

                try { if (missing.Count > 0) File.AppendAllLines(CheckedFile, missing); } catch { }

                Action finish = () =>
                {
                    running = false;
                    if (found.Count > 0)
                    {
                        IconPack.Reset(); MissionControl.ResetIcons();
                        if (DockForm.Instance != null) DockForm.Instance.RefreshIcons();
                    }
                    string text = (found.Count > 0 ? "Added icons for: " + string.Join(", ", found) + ".\n" : "No new icons were added.\n")
                        + (missing.Count > 0 ? "No match on macosicons.com for: " + string.Join(", ", missing) + ".\n" : "")
                        + (error != null ? "\nStopped early: " + error : "");
                    MacBox.Show(text.Trim(), "macOS icons", MessageBoxButtons.OK, MessageBoxIcon.Information);
                };
                if (ui != null) ui.Post(__ => finish(), null); else finish();
            });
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
