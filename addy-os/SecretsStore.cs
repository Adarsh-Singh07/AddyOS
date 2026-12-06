// Per-user encrypted secrets store using Windows DPAPI (ProtectedData / DataProtectionScope.CurrentUser).
// Stored in %APPDATA%\AddyOS\secrets.dat so API keys are never written in plain text to dock.txt or git.

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace AddyOS
{
    static class SecretsStore
    {
        public const string GeminiApiKey = "gemini-api-key";
        public const string MacOsIconsApiKey = "macosicons-key";

        static readonly object gate = new object();
        static readonly byte[] Entropy = Encoding.UTF8.GetBytes("AddyOS.Secrets.v1");
        static Dictionary<string, string> cache;

        public static string FilePath { get { return Path.Combine(AppPaths.DataDir, "secrets.dat"); } }

        static Dictionary<string, string> Load()
        {
            if (cache != null) return cache;
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(FilePath))
                {
                    byte[] cipher = File.ReadAllBytes(FilePath);
                    if (cipher.Length > 0)
                    {
                        byte[] plain = ProtectedData.Unprotect(cipher, Entropy, DataProtectionScope.CurrentUser);
                        string json = Encoding.UTF8.GetString(plain);
                        var raw = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
                        if (raw != null)
                        {
                            foreach (KeyValuePair<string, object> kv in raw)
                            {
                                string v = kv.Value as string;
                                if (!string.IsNullOrEmpty(v)) map[kv.Key] = v;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Program.Log("SecretsStore load: " + ex.Message);
            }
            cache = map;
            MigrateLegacyMacOsIconsKey(cache);
            return cache;
        }

        static void Save(Dictionary<string, string> map)
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            string json = new JavaScriptSerializer().Serialize(map);
            byte[] plain = Encoding.UTF8.GetBytes(json);
            byte[] cipher = ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);
            string tmp = FilePath + ".tmp";
            File.WriteAllBytes(tmp, cipher);
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
            else File.Move(tmp, FilePath);
        }

        static void MigrateLegacyMacOsIconsKey(Dictionary<string, string> map)
        {
            try
            {
                string legacy = SetCfg.Get("macosicons-key");
                if (string.IsNullOrWhiteSpace(legacy)) return;
                if (!map.ContainsKey(MacOsIconsApiKey) || string.IsNullOrWhiteSpace(map[MacOsIconsApiKey]))
                {
                    map[MacOsIconsApiKey] = legacy.Trim();
                    Save(map);
                }
                SetCfg.Set("macosicons-key", null, true);
            }
            catch (Exception ex)
            {
                Program.Log("SecretsStore migrate: " + ex.Message);
            }
        }

        public static string Get(string key)
        {
            if (string.IsNullOrEmpty(key)) return "";
            lock (gate)
            {
                string v;
                return Load().TryGetValue(key, out v) && v != null ? v : "";
            }
        }

        public static bool Has(string key)
        {
            return Get(key).Length > 0;
        }

        public static void Set(string key, string value)
        {
            if (string.IsNullOrEmpty(key)) return;
            lock (gate)
            {
                Dictionary<string, string> map = Load();
                string trimmed = (value ?? "").Trim();
                if (trimmed.Length == 0) map.Remove(key);
                else map[key] = trimmed;
                Save(map);
            }
        }
    }
}
