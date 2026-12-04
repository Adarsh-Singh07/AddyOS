// Control Center layout: which controls are in the panel (4-column grid, order and size) and in the menu bar.
// dock.txt: "@cclayout = id:WxH,..." and "@ccbar = id,...". An older "@cctiles"/"@ccsizes" layout is carried over.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace MacDock
{
    sealed class CcItem
    {
        public string Id; public int W, H;
        public CcItem(string id, int w, int h) { Id = id; W = w; H = h; }
        public CcItem Clone() { return new CcItem(Id, W, H); }
    }

    sealed class CcInfo
    {
        public string Id, Name, Glyph, Category;
        public Size[] Sizes; // the first is the default
        public CcInfo(string id, string name, string glyph, string category, params string[] sizes)
        {
            Id = id; Name = name; Glyph = glyph; Category = category;
            Sizes = sizes.Select(s => new Size(s[0] - '0', s[2] - '0')).ToArray();
        }
    }

    static class CcLayout
    {
        // Logical (96 dpi) metrics, measured from macOS Tahoe: 64 pt units, 12 pt gaps, four columns.
        public const int Unit = 64, Gap = 12, Cols = 4, Width = Cols * Unit + (Cols - 1) * Gap;
        public const int CardRadius = 26;

        static readonly string[] Tile = { "2x1", "1x1", "2x2", "4x1" };

        public static readonly CcInfo[] All =
        {
            new CcInfo("wifi", "Wi-Fi", "wifi", "Connectivity", Tile),
            new CcInfo("bluetooth", "Bluetooth", "bluetooth.tile", "Connectivity", Tile),
            new CcInfo("localsend", "LocalSend", "localsend", "Connectivity", Tile),
            new CcInfo("airdrop", "AirDrop", "airdrop", "Connectivity", Tile),
            new CcInfo("iphone", "File Share", "iphone", "Connectivity", Tile),
            new CcInfo("airplane","Airplane Mode", "airplane", "Connectivity", Tile),
            new CcInfo("cast", "Screen Mirroring", "mirror", "Connectivity", Tile),
            new CcInfo("battery", "Battery", "battery.full", "Battery", "2x1", "1x1"),
            new CcInfo("saver", "Battery Saver", "saver", "Battery", Tile),
            new CcInfo("stage", "Stage + Mirroring", "stage", "Desktop & Dock", "2x1"),
            new CcInfo("stagemanager", "Stage Manager", "stage", "Desktop & Dock", Tile),
            new CcInfo("widgets", "Widgets + Sidebar", "grid", "Desktop & Dock", "2x1"),
            new CcInfo("hidewidgets", "Hide Widgets", "hidewidgets", "Desktop & Dock", Tile),
            new CcInfo("project", "Project", "project", "Desktop & Dock", Tile),
            new CcInfo("display", "Display", "sunmin", "Display & Brightness", "4x1", "2x1"),
            new CcInfo("dark", "Dark Mode", "dark", "Display & Brightness", Tile),
            new CcInfo("nightlight", "Night Light", "warm", "Display & Brightness", Tile),
            new CcInfo("focus", "Focus", "moon", "Focus", Tile),
            new CcInfo("lock", "Lock Screen", "lock", "Lock Screen", Tile),
            new CcInfo("now", "Now Playing", "play", "Now Playing", "2x2", "4x2"),
            new CcInfo("shot", "Screenshot", "shot", "Screenshot", Tile),
            new CcInfo("rec", "Screen Record", "rec", "Screenshot", Tile),
            new CcInfo("sound", "Sound", "speakerwave", "Sounds", "4x1", "2x1"),
            new CcInfo("mute", "Mute", "mute", "Sounds", Tile),
            new CcInfo("accessibility", "Accessibility Shortcuts", "accessibility", "Accessibility", Tile),
            new CcInfo("magnifier", "Magnifier", "magnifier", "Accessibility", Tile),
            new CcInfo("narrator", "Narrator", "narrator", "Accessibility", Tile),
            new CcInfo("voice", "Voice Access", "voiceaccess", "Accessibility", Tile),
            new CcInfo("osk", "On-Screen Keyboard", "osk", "Accessibility", Tile),
            new CcInfo("hearing", "Hearing", "hearing", "Hearing", Tile),
            new CcInfo("captions", "Live Captions", "captions", "Hearing", Tile),
            new CcInfo("timer", "Timer", "timer", "Clock", Tile),
            new CcInfo("dictation", "Dictation", "dictation", "Accessibility", Tile),
            new CcInfo("calculator", "Calculator", "calculator", "Utilities", Tile),
            new CcInfo("pcmanager", "PC Manager", "pcmanager", "Utilities", Tile),
            new CcInfo("gameboost", "Game Boost", "gameboost", "Utilities", Tile),
            new CcInfo("quicknote", "Quick Note", "quicknote", "Utilities", Tile),
            new CcInfo("reminders", "Reminders", "reminders", "Utilities", Tile),
            new CcInfo("calendar", "Calendar", "calendar", "Utilities", Tile),
            new CcInfo("activity", "Activity Monitor", "activity", "Utilities", Tile),
            new CcInfo("quicklook", "Quick Look", "quicklook", "Utilities", Tile),
            new CcInfo("settings", "System Settings", "gear", "Utilities", Tile),
        };

        public static readonly string[] Suggestions = { "dark", "nightlight", "mute", "lock", "cast", "battery" };

        static readonly string[] DefaultIds = { "wifi", "now", "bluetooth", "localsend", "stage", "stagemanager", "focus", "widgets", "nightlight", "project", "saver", "airplane", "shot", "rec", "dark", "display", "sound" };

        public static CcInfo Info(string id) { return All.FirstOrDefault(i => i.Id == id); }

        public static List<CcItem> Default()
        {
            return DefaultIds.Select(id => { Size s = Info(id).Sizes[0]; return new CcItem(id, s.Width, s.Height); }).ToList();
        }

        public static List<CcItem> Load()
        {
            string v = SetCfg.Get("cclayout");
            if (v == null) return Migrate();
            var list = new List<CcItem>();
            foreach (string p in v.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] kv = p.Split(':');
                CcInfo info = Info(kv[0]);
                if (info == null || list.Any(i => i.Id == info.Id)) continue;
                Size s = info.Sizes[0];
                if (kv.Length == 2 && kv[1].Length == 3)
                {
                    var want = new Size(kv[1][0] - '0', kv[1][2] - '0');
                    if (info.Sizes.Contains(want)) s = want;
                }
                list.Add(new CcItem(info.Id, s.Width, s.Height));
            }
            return list;
        }

        // The layout saved before the grid: tile ids, wide/tall flags, and the two sliders fixed underneath.
        static List<CcItem> Migrate()
        {
            string tiles = SetCfg.Get("cctiles");
            if (tiles == null) return Default();
            var sizes = new Dictionary<string, int>();
            foreach (string p in (SetCfg.Get("ccsizes") ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] kv = p.Split(':'); int n;
                if (kv.Length == 2 && int.TryParse(kv[1], out n)) sizes[kv[0]] = n;
            }
            var list = new List<CcItem>();
            foreach (string id in tiles.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries).Concat(new[] { "display", "sound" }))
            {
                CcInfo info = Info(id);
                if (info == null || list.Any(i => i.Id == id)) continue;
                int f; sizes.TryGetValue(id, out f);
                var want = new Size((f & 1) != 0 ? 4 : info.Sizes[0].Width, (f & 2) != 0 ? 2 : info.Sizes[0].Height);
                if (want.Width == 4 && want.Height == 2 && id != "now") want.Width = 2;
                if (!info.Sizes.Contains(want)) want = info.Sizes[0];
                list.Add(new CcItem(id, want.Width, want.Height));
            }
            return list;
        }

        public static void Save(List<CcItem> list)
        {
            SetCfg.Set("cclayout", string.Join(",", list.Select(i => i.Id + ":" + i.W + "x" + i.H).ToArray()), true);
        }

        public static void Reset()
        {
            SetCfg.Set("cclayout", string.Join(",", Default().Select(i => i.Id + ":" + i.W + "x" + i.H).ToArray()), true);
            SetCfg.Set("ccnames", null, true);
            SetCfg.Set("ccbar", null, true);
            ScreenCapture.TileShot = true;
            ScreenCapture.TileRec = true;
        }

        // First free place, row by row. Returns cells (column, row, width, height), one per item.
        public static Rectangle[] Pack(IList<CcItem> items)
        {
            var used = new List<bool[]>();
            var res = new Rectangle[items.Count];
            for (int n = 0; n < items.Count; n++)
            {
                int w = Math.Min(Cols, items[n].W), h = Math.Max(1, items[n].H);
                bool placed = false;
                for (int y = 0; !placed; y++)
                    for (int x = 0; x + w <= Cols && !placed; x++)
                    {
                        bool free = true;
                        for (int j = y; j < y + h && free; j++)
                            for (int i = x; i < x + w && free; i++) free = j >= used.Count || !used[j][i];
                        if (!free) continue;
                        while (used.Count < y + h) used.Add(new bool[Cols]);
                        for (int j = y; j < y + h; j++) for (int i = x; i < x + w; i++) used[j][i] = true;
                        res[n] = new Rectangle(x, y, w, h);
                        placed = true;
                    }
            }
            return res;
        }

        // ---------- menu bar ----------

        // Controls that already have their own status item: dropping one on the menu bar switches that item on.
        public static string NativeBarId(string id)
        {
            switch (id)
            {
                case "wifi": case "bluetooth": case "sound": case "battery": return id;
                case "shot": return "screenshot";
                case "rec": return "record";
                default: return null;
            }
        }

        public static List<string> Bar()
        {
            return (SetCfg.Get("ccbar") ?? "").Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries).Where(id => Info(id) != null && NativeBarId(id) == null).Distinct().ToList();
        }

        public static void AddToBar(string id)
        {
            string native = NativeBarId(id);
            if (native != null)
            {
                if (native == "screenshot") ScreenCapture.BarShot = true;
                if (native == "record") ScreenCapture.BarRec = true;
                BarLayout.SetHidden(native, false);
                return;
            }
            BarLayout.SetHidden("ccbar", false);
            List<string> list = Bar();
            if (!list.Contains(id)) list.Add(id);
            SetCfg.Set("ccbar", string.Join(",", list.ToArray()), true);
        }

        public static void RemoveFromBar(string id)
        {
            List<string> list = Bar();
            list.Remove(id);
            SetCfg.Set("ccbar", list.Count == 0 ? null : string.Join(",", list.ToArray()), true);
        }
    }
}
