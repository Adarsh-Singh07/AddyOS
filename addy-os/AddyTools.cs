// Gemini Live agentic function calling + Google Search grounding for AddyOS (C# 5 / .NET Framework 4.x).
// All function declarations use NON_BLOCKING behavior so Gemini Live audio never stalls during execution.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;

namespace AddyOS
{
    static class AddyTools
    {
        static readonly object hookGate = new object();
        static bool registered;

        [DllImport("user32.dll")] static extern bool LockWorkStation();
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int X, int Y);
        [DllImport("user32.dll")] static extern void mouse_event(uint dwFlags, int dx, int dy, uint dwData, UIntPtr dwExtraInfo);
        delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);
        [DllImport("user32.dll")] static extern int GetWindowTextLength(IntPtr hWnd);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int Left, Top, Right, Bottom; }

        public static void EnsureRegistered()
        {
            lock (hookGate)
            {
                if (registered) return;
                registered = true;
                AddyLive.ToolCallReceived += HandleToolCall;
            }
        }

        public static object[] Declarations() { return Declarations(false); }

        public static object[] Declarations(bool compatible)
        {
            var decls = new object[]
            {
                Decl("remember_fact", "Save a fact, note, or preference to long-term Brain.",
                    Props(
                        Prop("category", "string", "Preferences, Projects, People, Routines, or Facts."),
                        Prop("fact", "string", "Concise fact to remember."),
                        Prop("importance", "integer", "1 to 5 (default 3).")
                    ), new[] { "fact" }, !compatible),

                Decl("recall_memories", "Search long-term Brain for saved facts or notes.",
                    Props(Prop("query", "string", "Search keywords.")),
                    new[] { "query" }, !compatible),

                Decl("forget_fact", "Delete matching saved memories.",
                    Props(Prop("topic", "string", "Keyword or phrase to remove.")),
                    new[] { "topic" }, !compatible),

                Decl("set_volume", "Set master volume (0-100) or mute/unmute.",
                    Props(
                        Prop("level", "integer", "0 to 100."),
                        Prop("mute", "boolean", "True to mute, false to unmute.")
                    ), null, !compatible),

                Decl("set_brightness", "Set display brightness (0-100).",
                    Props(Prop("level", "integer", "0 to 100.")),
                    new[] { "level" }, !compatible),

                Decl("toggle_dark_mode", "Toggle or set Dark Mode.",
                    Props(Prop("enabled", "boolean", "True for Dark, false for Light.")), null, !compatible),

                Decl("toggle_dnd", "Toggle or set Do Not Disturb mode.",
                    Props(
                        Prop("enabled", "boolean", "True for on, false for off."),
                        Prop("minutes", "integer", "Optional auto-end minutes.")
                    ), null, !compatible),

                Decl("toggle_radio", "Turn Wi-Fi or Bluetooth on or off.",
                    Props(
                        Prop("device", "string", "'wifi' or 'bluetooth'."),
                        Prop("enabled", "boolean", "True for on, false for off.")
                    ), new[] { "device", "enabled" }, !compatible),

                Decl("get_system_status", "Read CPU, RAM, battery, volume, brightness, Dark Mode, DND, radios, timer, reminders.",
                    null, null, !compatible),

                Decl("power_action", "Lock, sleep, restart, or shutdown. Requires confirmed=true after asking Boss.",
                    Props(
                        Prop("action", "string", "lock, sleep, restart, or shutdown."),
                        Prop("confirmed", "boolean", "True only after Boss explicitly confirms.")
                    ), new[] { "action" }, !compatible),

                Decl("open_application", "Launch any installed app, browser, or utility by name.",
                    Props(Prop("name", "string", "App name, e.g. Chrome, Notepad, Calculator, VS Code, Spotify, Settings.")),
                    new[] { "name" }, !compatible),

                Decl("close_application", "Close a running app/window immediately by name or 'this app' / 'current window'.",
                    Props(Prop("name", "string", "App/window name or 'this app'.")),
                    new[] { "name" }, !compatible),

                Decl("switch_app", "Focus or switch to an already open application window.",
                    Props(Prop("app_name", "string", "Running app or window title to focus.")),
                    new[] { "app_name" }, !compatible),

                Decl("tab_and_app_control", "Send tab or app shortcut in the active window (new_tab, close_tab, next_tab, prev_tab, reopen_tab, refresh, go_back, go_forward, zoom_in, zoom_out, zoom_reset, find, save, select_all, copy, paste, undo, switch_tab_number).",
                    Props(
                        Prop("action", "string", "Control action name."),
                        Prop("value", "string", "Optional tab number 1-9 for switch_tab_number.")
                    ), new[] { "action" }, !compatible),

                Decl("type_text", "Type/paste text into the currently focused input box or document.",
                    Props(
                        Prop("text", "string", "Text to insert."),
                        Prop("press_enter", "boolean", "True to press Enter after inserting.")
                    ), new[] { "text" }, !compatible),

                Decl("open_system_utility", "Open a Windows utility directly (wifi_settings, bluetooth_settings, display_settings, sound_settings, battery_settings, task_manager, control_panel, file_explorer, downloads, desktop, documents, windows_update, apps_features, device_manager, powershell, terminal, snipping_tool).",
                    Props(Prop("utility", "string", "Utility identifier.")),
                    new[] { "utility" }, !compatible),

                Decl("web_search", "Fast live web search returning instant answers and top links.",
                    Props(Prop("query", "string", "Search query.")),
                    new[] { "query" }, !compatible),

                Decl("search_files", "Search indexed local files and folders.",
                    Props(Prop("query", "string", "Filename or keywords.")),
                    new[] { "query" }, !compatible),

                Decl("open_url", "Open an http:// or https:// URL in the default browser.",
                    Props(Prop("url", "string", "Full URL.")),
                    new[] { "url" }, !compatible),

                Decl("window_action", "Control active window: minimize, maximize, restore, close, snap_left, snap_right.",
                    Props(Prop("action", "string", "Window action.")),
                    new[] { "action" }, !compatible),

                Decl("set_timer", "Start or cancel a countdown timer.",
                    Props(
                        Prop("action", "string", "'start' or 'cancel'."),
                        Prop("seconds", "integer", "Duration in seconds.")
                    ), new[] { "action" }, !compatible),

                Decl("set_reminder", "Create a persistent scheduled reminder (e.g. 'tomorrow 9am', 'in 20 minutes').",
                    Props(
                        Prop("title", "string", "Reminder text."),
                        Prop("due_iso_datetime", "string", "Due ISO datetime or natural time phrase."),
                        Prop("recurrence", "string", "'', 'daily', 'weekly', or 'weekdays'."),
                        Prop("action", "string", "Legacy alias."),
                        Prop("text", "string", "Legacy title alias.")
                    ), null, !compatible),

                Decl("list_reminders", "List upcoming scheduled reminders.", null, null, !compatible),

                Decl("delete_reminder", "Delete a scheduled reminder by keyword or ID.",
                    Props(Prop("query", "string", "Keyword or reminder ID.")),
                    new[] { "query" }, !compatible),

                Decl("play_media", "Autoplay a song, artist, playlist, or video directly on YouTube or Spotify.",
                    Props(
                        Prop("query", "string", "Song, artist, or video to play."),
                        Prop("service", "string", "'youtube', 'spotify', or 'default'.")
                    ), new[] { "query" }, !compatible),

                Decl("media_control", "Media playback control: play, pause, toggle, next, previous, stop.",
                    Props(Prop("action", "string", "Media action.")),
                    new[] { "action" }, !compatible),

                Decl("dismiss_assistant", "Dismiss Addy and end the live voice session.",
                    Props(Prop("reason", "string", "Optional reason.")), null, !compatible),

                Decl("get_weather", "Get current cached weather forecast.", null, null, !compatible),

                Decl("take_screenshot", "Capture a screen screenshot.", null, null, !compatible),

                Decl("clipboard_tool", "Read or write clipboard text.",
                    Props(
                        Prop("action", "string", "'read' or 'write'."),
                        Prop("text", "string", "Text when action is write.")
                    ), new[] { "action" }, !compatible),

                Decl("calculate_or_convert", "Evaluate math or unit/currency conversions offline.",
                    Props(Prop("expression", "string", "Math or conversion expression.")),
                    new[] { "expression" }, !compatible),

                Decl("inspect_screen", "Capture the display so you can see what is on screen.",
                    Props(Prop("focus", "string", "What to look at.")), null, !compatible)
            };

            if (compatible || !AddyLive.GroundingOn)
                return new object[] { new Dictionary<string, object> { { "functionDeclarations", decls } } };

            return new object[]
            {
                new Dictionary<string, object> { { "googleSearch", new Dictionary<string, object>() } },
                new Dictionary<string, object> { { "functionDeclarations", decls } }
            };
        }

        static Dictionary<string, object> Decl(string name, string description, Dictionary<string, object> properties, string[] required, bool includeBehavior)
        {
            var schema = new Dictionary<string, object>
            {
                { "type", "OBJECT" },
                { "properties", properties ?? new Dictionary<string, object>() }
            };
            if (required != null && required.Length > 0) schema["required"] = required;

            var d = new Dictionary<string, object>
            {
                { "name", name },
                { "description", description },
                { "parameters", schema }
            };
            if (includeBehavior) d["behavior"] = "NON_BLOCKING";
            return d;
        }

        static Dictionary<string, object> Props(params KeyValuePair<string, Dictionary<string, object>>[] entries)
        {
            var d = new Dictionary<string, object>();
            foreach (var kv in entries) d[kv.Key] = kv.Value;
            return d;
        }

        static KeyValuePair<string, Dictionary<string, object>> Prop(string name, string jsonType, string description)
        {
            return new KeyValuePair<string, Dictionary<string, object>>(name, new Dictionary<string, object>
            {
                { "type", jsonType.ToUpperInvariant() },
                { "description", description }
            });
        }

        static void HandleToolCall(Dictionary<string, object> tc)
        {
            if (tc == null) return;
            object callsObj;
            if (!tc.TryGetValue("functionCalls", out callsObj)) return;
            var calls = callsObj as object[];
            if (calls == null || calls.Length == 0) return;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                var responses = new List<object>();
                foreach (object item in calls)
                {
                    var call = item as Dictionary<string, object>;
                    if (call == null) continue;
                    string id = Str(call, "id");
                    string name = Str(call, "name");
                    Dictionary<string, object> args = call.ContainsKey("args") ? call["args"] as Dictionary<string, object> : null;
                    if (args == null) args = new Dictionary<string, object>();

                    Dictionary<string, object> result;
                    try { result = Execute(name, args); }
                    catch (Exception ex)
                    {
                        Program.Log("AddyTool error (" + name + "): " + ex.Message);
                        result = Err(ex.Message);
                    }

                    Program.Log("AddyTool " + name + " -> " + (result.ContainsKey("ok") && result["ok"] is bool && (bool)result["ok"] ? "ok" : Str(result, "message")));
                    responses.Add(new Dictionary<string, object>
                    {
                        { "id", id },
                        { "name", name },
                        { "response", new Dictionary<string, object> { { "result", result } } }
                    });
                }
                if (responses.Count > 0) AddyLive.SendToolResponse(responses.ToArray());
            });
        }

        static Dictionary<string, object> Execute(string name, Dictionary<string, object> args)
        {
            switch (name)
            {
                case "remember_fact":
                {
                    string cat = Str(args, "category");
                    string fact = Str(args, "fact");
                    int imp = OptInt(args, "importance") ?? 3;
                    if (string.IsNullOrWhiteSpace(fact)) return Err("Missing fact.");
                    AddyBrainStore.RememberFact(cat, fact, imp);
                    return Ok("Remembered under [" + (string.IsNullOrWhiteSpace(cat) ? "Facts" : cat.Trim()) + "]: " + fact.Trim());
                }

                case "recall_memories":
                {
                    string query = Str(args, "query");
                    var hits = AddyBrainStore.RecallMemories(query, 8);
                    var mapped = hits.Select(m => new Dictionary<string, object>
                    {
                        { "category", m.Category },
                        { "fact", m.Fact },
                        { "importance", m.Importance }
                    }).ToArray();
                    return new Dictionary<string, object>
                    {
                        { "ok", true },
                        { "count", mapped.Length },
                        { "memories", mapped },
                        { "message", mapped.Length == 0 ? "No saved memories matched." : "Found " + mapped.Length + " relevant memory item(s)." }
                    };
                }

                case "forget_fact":
                {
                    string topic = Str(args, "topic");
                    int count = AddyBrainStore.ForgetFact(topic);
                    return Ok(count > 0 ? "Removed " + count + " matching entry(s) from Brain memory." : "No matching entry found.");
                }

                case "set_volume":
                {
                    float cur = Audio.Volume;
                    if (cur < 0) return Err("No active sound output device.");
                    bool? mute = OptBool(args, "mute");
                    if (mute.HasValue) Audio.Muted = mute.Value;
                    int? lvl = OptInt(args, "level");
                    if (lvl.HasValue)
                    {
                        int clamped = Math.Max(0, Math.Min(100, lvl.Value));
                        Audio.SetLatest(clamped / 100f);
                        if (clamped > 0 && Audio.Muted && (!mute.HasValue || !mute.Value)) Audio.Muted = false;
                    }
                    int nowPct = (int)Math.Round(Math.Max(0, Audio.Volume) * 100);
                    return new Dictionary<string, object> { { "ok", true }, { "volume", nowPct }, { "muted", Audio.Muted }, { "message", "Volume " + nowPct + "%" + (Audio.Muted ? " (muted)" : "") } };
                }

                case "set_brightness":
                {
                    int now = Brightness.Get();
                    if (now < 0) return Err("This display does not support brightness control.");
                    int? lvl = OptInt(args, "level");
                    if (!lvl.HasValue) return new Dictionary<string, object> { { "ok", true }, { "brightness", now }, { "message", "Brightness is " + now + "%." } };
                    int clamped = Math.Max(0, Math.Min(100, lvl.Value));
                    Brightness.SetLatest(clamped);
                    return new Dictionary<string, object> { { "ok", true }, { "brightness", clamped }, { "message", "Brightness set to " + clamped + "%." } };
                }

                case "toggle_dark_mode":
                {
                    bool? want = OptBool(args, "enabled");
                    bool target = want.HasValue ? want.Value : !DarkMode.IsOn();
                    DarkMode.Set(target);
                    return new Dictionary<string, object> { { "ok", true }, { "darkMode", target }, { "message", target ? "Dark Mode enabled." : "Light Mode enabled." } };
                }

                case "toggle_dnd":
                case "set_focus_mode":
                {
                    bool? want = OptBool(args, "enabled");
                    bool on = want.HasValue ? want.Value : !DoNotDisturb.IsOn();
                    int? mins = OptInt(args, "minutes");
                    int duration = (on && mins.HasValue) ? Math.Max(0, Math.Min(1440, mins.Value)) : 0;
                    RunUi(() => { CcFocus.Set(null, null); FocusTimer.Start(on, duration); });
                    return new Dictionary<string, object> { { "ok", true }, { "dnd", on }, { "minutes", duration }, { "message", "Do Not Disturb " + (on ? "on" + (duration > 0 ? " for " + duration + " min" : "") : "off") + "." } };
                }

                case "toggle_radio":
                {
                    string dev = Str(args, "device").Trim().ToLowerInvariant();
                    string kind = dev == "wifi" || dev == "wi-fi" ? "WiFi" : dev == "bluetooth" || dev == "bt" ? "Bluetooth" : null;
                    if (kind == null) return Err("Device must be 'wifi' or 'bluetooth'.");
                    bool? want = OptBool(args, "enabled");
                    bool cur = DeviceFeed.RadioOn(kind) ?? false;
                    bool target = want.HasValue ? want.Value : !cur;
                    bool changed = DeviceFeed.SetRadio(kind, target);
                    return new Dictionary<string, object>
                    {
                        { "ok", changed },
                        { "device", kind },
                        { "enabled", target },
                        { "message", changed ? (kind + " turned " + (target ? "on." : "off.")) : ("Windows denied changing " + kind + " radio.") }
                    };
                }

                case "get_system_status":
                {
                    SystemInfo.UpdateFast();
                    var res = new Dictionary<string, object>
                    {
                        { "ok", true },
                        { "cpuPercent", Math.Round((double)SystemInfo.Cpu, 1) },
                        { "ramPercent", Math.Round((double)SystemInfo.Ram, 1) },
                        { "hasBattery", SystemInfo.HasBattery },
                        { "batteryPercent", SystemInfo.BatteryPercent },
                        { "charging", SystemInfo.Charging },
                        { "volumePercent", Audio.Volume >= 0 ? (int)Math.Round(Audio.Volume * 100) : -1 },
                        { "muted", Audio.Muted },
                        { "brightnessPercent", Brightness.Get() },
                        { "darkMode", DarkMode.IsOn() },
                        { "doNotDisturb", DoNotDisturb.IsOn() },
                        { "wifiOn", DeviceFeed.RadioOn("WiFi") },
                        { "bluetoothOn", DeviceFeed.RadioOn("Bluetooth") },
                        { "openReminders", IslandNotes.Items.Count },
                        { "timerActive", DeskArt.SharedTimer.Active },
                        { "localTime", DateTime.Now.ToString("h:mm tt, dddd d MMMM yyyy") }
                    };
                    return res;
                }

                case "power_action":
                {
                    string act = Str(args, "action").Trim().ToLowerInvariant();
                    bool confirmed = OptBool(args, "confirmed") ?? false;
                    if (act != "lock" && act != "sleep" && act != "restart" && act != "shutdown")
                        return Err("Unknown power action '" + act + "'.");
                    if (!confirmed)
                    {
                        return new Dictionary<string, object>
                        {
                            { "ok", false },
                            { "needs_confirmation", true },
                            { "message", "Ask the user for explicit spoken confirmation before running '" + act + "', then call power_action again with confirmed=true." }
                        };
                    }
                    ThreadPool.QueueUserWorkItem(__ =>
                    {
                        Thread.Sleep(700);
                        try
                        {
                            if (act == "lock") LockWorkStation();
                            else if (act == "sleep") RunUi(() => Application.SetSuspendState(PowerState.Suspend, false, false));
                            else if (act == "restart") Process.Start(new ProcessStartInfo("shutdown", "/r /t 2") { CreateNoWindow = true, UseShellExecute = false });
                            else if (act == "shutdown") Process.Start(new ProcessStartInfo("shutdown", "/s /t 2") { CreateNoWindow = true, UseShellExecute = false });
                        }
                        catch (Exception ex) { Program.Log("AddyTools power_action: " + ex.Message); }
                    });
                    return Ok("Executing " + act + " now.");
                }

                case "open_application":
                {
                    string query = Str(args, "name");
                    if (string.IsNullOrWhiteSpace(query)) return Err("Missing application name.");
                    string opened = LaunchAppByName(query);
                    return opened != null ? Ok("Launched " + opened + ".") : Err("Could not find installed application '" + query + "'.");
                }

                case "close_application":
                {
                    return CloseApplicationByName(Str(args, "name"));
                }

                case "switch_app":
                {
                    return SwitchToAppByName(Str(args, "app_name"));
                }

                case "tab_and_app_control":
                {
                    return RunTabAndAppControl(Str(args, "action"), Str(args, "value"));
                }

                case "type_text":
                {
                    string txt = Str(args, "text");
                    bool pressEnter = OptBool(args, "press_enter") ?? false;
                    return TypeTextIntoFocus(txt, pressEnter);
                }

                case "open_system_utility":
                {
                    return OpenSystemUtility(Str(args, "utility"));
                }

                case "web_search":
                {
                    return FastWebSearch(Str(args, "query"));
                }

                case "search_files":
                {
                    string query = Str(args, "query");
                    if (string.IsNullOrWhiteSpace(query)) return Err("Missing search query.");
                    var hits = AddyIndex.Files(query).Take(8).Select(x => new Dictionary<string, object>
                    {
                        { "name", x.Key },
                        { "path", x.Value },
                        { "isFolder", Directory.Exists(x.Value) }
                    }).ToArray();
                    return new Dictionary<string, object> { { "ok", true }, { "count", hits.Length }, { "files", hits }, { "message", hits.Length + " file match(es) found." } };
                }

                case "open_url":
                {
                    string url = Str(args, "url").Trim();
                    Uri parsed;
                    if (!Uri.TryCreate(url, UriKind.Absolute, out parsed) || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
                        return Err("Only valid http:// or https:// URLs are allowed.");
                    Process.Start(new ProcessStartInfo(parsed.AbsoluteUri) { UseShellExecute = true });
                    return Ok("Opened " + parsed.Host + " in default browser.");
                }

                case "window_action":
                {
                    string act = Str(args, "action").Trim().ToLowerInvariant();
                    IntPtr fg = GetForegroundWindow();
                    if (fg == IntPtr.Zero) return Err("No active foreground window.");
                    uint pid; GetWindowThreadProcessId(fg, out pid);
                    using (Process me = Process.GetCurrentProcess()) if (pid == (uint)me.Id) return Err("Active window belongs to AddyOS.");
                    var cls = new StringBuilder(64);
                    GetClassName(fg, cls, cls.Capacity);
                    string c = cls.ToString();
                    if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd") return Err("Cannot perform window action on desktop shell.");

                    Screen sc = Screen.FromHandle(fg);
                    Rectangle wa = sc.WorkingArea;
                    if (act == "minimize") ShowWindowAsync(fg, 6);
                    else if (act == "maximize") ShowWindowAsync(fg, 3);
                    else if (act == "restore") ShowWindowAsync(fg, 9);
                    else if (act == "close") PostMessage(fg, 0x0010, IntPtr.Zero, IntPtr.Zero);
                    else if (act == "snap_left") { ShowWindowAsync(fg, 9); SetWindowPos(fg, IntPtr.Zero, wa.Left, wa.Top, wa.Width / 2, wa.Height, 0x0004 | 0x0040); }
                    else if (act == "snap_right") { ShowWindowAsync(fg, 9); SetWindowPos(fg, IntPtr.Zero, wa.Left + wa.Width / 2, wa.Top, wa.Width / 2, wa.Height, 0x0004 | 0x0040); }
                    else return Err("Unknown window_action '" + act + "'.");
                    return Ok("Performed window action: " + act + ".");
                }

                case "set_timer":
                {
                    string act = Str(args, "action").Trim().ToLowerInvariant();
                    if (act == "cancel")
                    {
                        bool ok = false;
                        RunUi(() => { ok = IslandForm.CancelTimerRemote(); });
                        return Ok(ok ? "Timer cancelled." : "No timer was running.");
                    }
                    int secs = OptInt(args, "seconds") ?? 0;
                    if (secs <= 0) return Err("Provide positive 'seconds' to start a timer.");
                    secs = Math.Min(86400, secs);
                    RunUi(() => IslandForm.StartTimerSecondsRemote(secs));
                    return Ok("Timer started for " + secs + " seconds.");
                }

                case "set_reminder":
                {
                    string act = Str(args, "action").Trim().ToLowerInvariant();
                    if (act == "list") goto case "list_reminders";
                    string title = Str(args, "title");
                    if (string.IsNullOrWhiteSpace(title)) title = Str(args, "text");
                    if (string.IsNullOrWhiteSpace(title)) return Err("Missing reminder title.");
                    string due = Str(args, "due_iso_datetime");
                    string rec = Str(args, "recurrence");
                    string rErr;
                    BrainReminderItem saved = AddyBrainStore.AddReminder(title, due, rec, out rErr);
                    if (saved == null) return Err(rErr ?? "Could not save reminder.");
                    return new Dictionary<string, object>
                    {
                        { "ok", true },
                        { "id", saved.Id },
                        { "due", saved.DueLocalIso },
                        { "message", "Reminder scheduled for " + saved.DueLocalIso + ": " + saved.Title }
                    };
                }

                case "list_reminders":
                {
                    var items = AddyBrainStore.ListReminders(false);
                    var arr = items.Take(12).Select(r => new Dictionary<string, object>
                    {
                        { "id", r.Id },
                        { "title", r.Title },
                        { "due", r.DueLocalIso },
                        { "recurrence", r.Recurrence ?? "" }
                    }).ToArray();
                    return new Dictionary<string, object>
                    {
                        { "ok", true },
                        { "count", arr.Length },
                        { "reminders", arr },
                        { "message", arr.Length == 0 ? "No active scheduled reminders." : arr.Length + " upcoming reminder(s)." }
                    };
                }

                case "delete_reminder":
                {
                    string q = Str(args, "query");
                    if (string.IsNullOrWhiteSpace(q)) return Err("Missing reminder query.");
                    int removed = AddyBrainStore.DeleteReminder(q);
                    return Ok(removed > 0 ? "Deleted " + removed + " reminder(s)." : "No active reminder matched '" + q + "'.");
                }

                case "play_media":
                {
                    return PlayMediaDirect(Str(args, "query"), Str(args, "service"));
                }

                case "media_control":
                {
                    string act = Str(args, "action").Trim().ToLowerInvariant();
                    bool currentlyPlaying = Feed.Media != null && Feed.Media.Playing;
                    if (act == "play")
                    {
                        if (!currentlyPlaying) SendVk(0xB3);
                        return Ok("Media playing.");
                    }
                    if (act == "pause")
                    {
                        if (currentlyPlaying) SendVk(0xB3);
                        else SendVk(0xB3);
                        return Ok("Media paused.");
                    }
                    if (act == "toggle" || act == "play_pause")
                    {
                        SendVk(0xB3);
                        return Ok("Toggled media playback.");
                    }
                    if (act == "next" || act == "skip")
                    {
                        SendVk(0xB0);
                        return Ok("Skipped to next track.");
                    }
                    if (act == "previous" || act == "prev" || act == "back")
                    {
                        SendVk(0xB1);
                        return Ok("Went to previous track.");
                    }
                    if (act == "stop")
                    {
                        SendVk(0xB2);
                        return Ok("Stopped media.");
                    }
                    return Err("Unknown media action '" + act + "'. Use play, pause, toggle, next, previous, or stop.");
                }

                case "dismiss_assistant":
                {
                    AddyLive.RequestDismiss(650);
                    return Ok("Dismissing assistant now.");
                }

                case "get_weather":
                {
                    WxData d = WeatherFeed.Data;
                    if (d == null) return Err("No weather forecast cached yet. Enable internet features in Settings > Dynamic Island > Internet.");
                    return new Dictionary<string, object>
                    {
                        { "ok", true },
                        { "temp", WeatherFeed.Deg(d.Temp) },
                        { "condition", IslandForm.WidgetCondition(d.Code) },
                        { "message", "Currently " + IslandForm.WidgetCondition(d.Code) + " and " + WeatherFeed.Deg(d.Temp) + " degrees." }
                    };
                }

                case "take_screenshot":
                {
                    RunUi(() => ScreenCapture.Screenshot());
                    return Ok("Screenshot captured.");
                }

                case "clipboard_tool":
                {
                    string act = Str(args, "action").Trim().ToLowerInvariant();
                    if (act == "read")
                    {
                        string clip = RunSta(() => Clipboard.ContainsText() ? (Clipboard.GetText() ?? "") : "");
                        if (clip.Length > 2000) clip = clip.Substring(0, 2000) + "...";
                        return new Dictionary<string, object> { { "ok", true }, { "text", clip }, { "message", clip.Length == 0 ? "Clipboard is empty." : "Read clipboard text (" + clip.Length + " chars)." } };
                    }
                    if (act == "write")
                    {
                        string txt = Str(args, "text");
                        RunSta(() => { Clipboard.SetText(txt ?? ""); return ""; });
                        return Ok("Copied text to clipboard.");
                    }
                    return Err("Action must be 'read' or 'write'.");
                }

                case "calculate_or_convert":
                {
                    string expr = Str(args, "expression");
                    if (string.IsNullOrWhiteSpace(expr)) return Err("Missing expression.");
                    string note;
                    string answer = IslandCalc.Evaluate(expr, out note);
                    if (string.IsNullOrEmpty(answer)) return Err("Could not evaluate expression.");
                    return new Dictionary<string, object> { { "ok", true }, { "answer", answer }, { "note", note ?? "" }, { "message", answer } };
                }

                case "inspect_screen":
                {
                    byte[] jpeg = CaptureScreenJpeg();
                    if (jpeg == null || jpeg.Length == 0) return Err("Failed to capture display frame.");
                    AddyLive.SendVideoFrame(jpeg);
                    return Ok("Captured current display frame (" + (jpeg.Length / 1024) + " KB) and sent it into live session context.");
                }

                default:
                    return Err("Unknown tool '" + name + "'.");
            }
        }

        static byte[] CaptureScreenJpeg()
        {
            Rectangle b = Screen.PrimaryScreen.Bounds;
            int maxW = 1280;
            int w = b.Width > maxW ? maxW : b.Width;
            int h = Math.Max(1, (int)Math.Round(b.Height * (w / (double)b.Width)));
            using (var full = new Bitmap(b.Width, b.Height, PixelFormat.Format24bppRgb))
            {
                using (Graphics g = Graphics.FromImage(full)) g.CopyFromScreen(b.Location, Point.Empty, b.Size);
                using (var scaled = (w == b.Width) ? null : new Bitmap(full, new Size(w, h)))
                using (var ms = new MemoryStream())
                {
                    Bitmap src = scaled ?? full;
                    ImageCodecInfo jpg = ImageCodecInfo.GetImageEncoders().FirstOrDefault(c => c.FormatID == ImageFormat.Jpeg.Guid);
                    if (jpg != null)
                    {
                        using (var ep = new EncoderParameters(1))
                        {
                            ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 75L);
                            src.Save(ms, jpg, ep);
                        }
                    }
                    else src.Save(ms, ImageFormat.Jpeg);
                    return ms.ToArray();
                }
            }
        }

        static void SendVk(byte vk)
        {
            NativeMethods.keybd_event(vk, 0, 0, UIntPtr.Zero);
            NativeMethods.keybd_event(vk, 0, 2, UIntPtr.Zero);
        }

        static bool HasSpotifyProtocolOrInstall()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey("spotify"))
                    if (k != null) return true;
            }
            catch { }
            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (File.Exists(Path.Combine(roaming, @"Spotify\Spotify.exe"))) return true;
            return FindBestApp("spotify") != null;
        }

        internal sealed class AppEntry
        {
            public string Name;
            public string Flat;
            public string Target;
            public bool IsAppsFolder;
        }

        static readonly object appIndexGate = new object();
        static List<AppEntry> cachedAppIndex;
        static DateTime appIndexBuiltUtc = DateTime.MinValue;

        static readonly Dictionary<string, string> AppAliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "vscode", "visual studio code" },
            { "code", "visual studio code" },
            { "vsc", "visual studio code" },
            { "chrome", "google chrome" },
            { "edge", "microsoft edge" },
            { "calc", "calculator" },
            { "files", "file explorer" },
            { "explorer", "file explorer" },
            { "powershell", "windows powershell" },
            { "pwsh", "powershell" },
            { "terminal", "windows terminal" },
            { "wt", "windows terminal" },
            { "taskmgr", "task manager" }
        };

        public static void WarmAppIndex()
        {
            GetOrBuildAppIndex(false);
        }

        static string FlatNorm(string s)
        {
            return Regex.Replace((s ?? "").ToLowerInvariant(), @"[^\p{L}\p{N}]", "");
        }

        static List<AppEntry> GetOrBuildAppIndex(bool force)
        {
            lock (appIndexGate)
            {
                if (!force && cachedAppIndex != null && (DateTime.UtcNow - appIndexBuiltUtc).TotalMinutes < 15)
                    return cachedAppIndex;
            }

            var list = new List<AppEntry>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Action<string, string, bool> add = (name, target, isFolder) =>
            {
                name = (name ?? "").Trim();
                target = (target ?? "").Trim();
                if (name.Length == 0 || target.Length == 0) return;
                string key = name + "|" + target;
                if (!seen.Add(key)) return;
                list.Add(new AppEntry { Name = name, Flat = FlatNorm(name), Target = target, IsAppsFolder = isFolder });
            };

            try
            {
                AppDirectory.Build();
                List<KeyValuePair<string, string>> uwp;
                lock (AppDirectory.Names) uwp = AppDirectory.Apps.ToList();
                foreach (var kv in uwp) add(kv.Key, ShellIcons.AppsFolderPrefix + kv.Value, true);
            }
            catch { }

            try
            {
                DockForm dock = DockForm.Instance;
                if (dock != null)
                    foreach (var kv in dock.SnapshotPinnedAppTargets()) add(kv.Key, kv.Value, ShellIcons.IsAppsFolderItem(kv.Value));
            }
            catch { }

            string[] startDirs =
            {
                Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
                Environment.GetFolderPath(Environment.SpecialFolder.StartMenu)
            };
            foreach (string dir in startDirs)
            {
                if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;
                try
                {
                    foreach (string lnk in Directory.GetFiles(dir, "*.lnk", SearchOption.AllDirectories))
                    {
                        string title = Path.GetFileNameWithoutExtension(lnk);
                        if (title.IndexOf("uninstall", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        add(title, lnk, false);
                    }
                }
                catch { }
            }

            lock (appIndexGate)
            {
                cachedAppIndex = list;
                appIndexBuiltUtc = DateTime.UtcNow;
            }
            return list;
        }

        static int Levenshtein(string a, string b)
        {
            if (a.Length == 0) return b.Length;
            if (b.Length == 0) return a.Length;
            var d = new int[a.Length + 1, b.Length + 1];
            for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
            for (int j = 0; j <= b.Length; j++) d[0, j] = j;
            for (int i = 1; i <= a.Length; i++)
                for (int j = 1; j <= b.Length; j++)
                {
                    int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                }
            return d[a.Length, b.Length];
        }

        internal static AppEntry FindBestApp(string query)
        {
            string qRaw = (query ?? "").Trim();
            if (qRaw.Length == 0) return null;
            string aliasTarget;
            string flatWant = FlatNorm(qRaw);
            if (AppAliases.TryGetValue(flatWant, out aliasTarget) || AppAliases.TryGetValue(qRaw, out aliasTarget))
                flatWant = FlatNorm(aliasTarget);
            if (flatWant.Length == 0) return null;

            string[] tokens = Regex.Split(qRaw.ToLowerInvariant(), @"[\s\-_.]+").Where(t => t.Length > 0).ToArray();
            List<AppEntry> index = GetOrBuildAppIndex(false);
            AppEntry best = null;
            int bestScore = 0;

            foreach (AppEntry e in index)
            {
                if (e.Flat.Length == 0) continue;
                int score = 0;
                if (e.Flat == flatWant) score = 1000;
                else if (e.Flat.StartsWith(flatWant)) score = 860 - Math.Min(60, e.Flat.Length - flatWant.Length);
                else if (e.Flat.Contains(flatWant)) score = 740 - Math.Min(80, e.Flat.Length - flatWant.Length);
                else if (tokens.Length > 1 && tokens.All(tok => e.Name.IndexOf(tok, StringComparison.OrdinalIgnoreCase) >= 0)) score = 680;
                else
                {
                    int dist = Levenshtein(flatWant, e.Flat);
                    int maxDist = Math.Max(1, flatWant.Length / 3);
                    if (dist <= maxDist) score = 540 - dist * 60;
                }
                if (score > bestScore)
                {
                    bestScore = score;
                    best = e;
                }
            }
            return bestScore >= 400 ? best : null;
        }

        internal static string LaunchAppByName(string query)
        {
            return RunSta(() =>
            {
                string q = query.Trim().ToLowerInvariant();
                if (q == "settings" || q == "windows settings") { Process.Start("ms-settings:"); return "Windows Settings"; }
                if (q == "addyos settings" || q == "dock settings") { RunUi(() => SettingsForm.ShowSettings()); return "AddyOS Settings"; }
                if (q == "explorer" || q == "file explorer" || q == "files") { Process.Start("explorer.exe"); return "File Explorer"; }
                if (q == "cmd" || q == "command prompt") { Process.Start("cmd.exe"); return "Command Prompt"; }
                if (q == "terminal" || q == "windows terminal") { try { Process.Start("wt.exe"); return "Windows Terminal"; } catch { } }
                if (q == "notepad") { Process.Start("notepad.exe"); return "Notepad"; }
                if (q == "calculator" || q == "calc") { Pwa.Launch(CalculatorApp.Target); return "Calculator"; }

                AppEntry best = FindBestApp(query);
                if (best != null)
                {
                    if (best.IsAppsFolder) Pwa.Launch(best.Target);
                    else Process.Start(new ProcessStartInfo(best.Target) { UseShellExecute = true });
                    return best.Name;
                }
                return null;
            });
        }

        internal static string ResolveYouTubeWatchUrl(string query)
        {
            string q = (query ?? "").Trim();
            if (q.Length == 0) return null;
            string searchUrl = "https://www.youtube.com/results?search_query=" + Uri.EscapeDataString(q);
            try
            {
                string html = HttpGetString(searchUrl, 5000);
                if (!string.IsNullOrEmpty(html))
                {
                    Match m = Regex.Match(html, @"""videoId""\s*:\s*""([a-zA-Z0-9_-]{11})""");
                    if (m.Success)
                        return "https://www.youtube.com/watch?v=" + m.Groups[1].Value + "&autoplay=1";
                }
            }
            catch (Exception ex) { Program.Log("AddyTools ResolveYouTube: " + ex.Message); }
            return searchUrl;
        }

        internal static string ResolveSpotifyUri(string query, out string kind, out string webUrl)
        {
            kind = "track";
            webUrl = null;
            string q = (query ?? "").Trim();
            if (q.Length == 0) return null;

            string low = q.ToLowerInvariant();
            string wantKind = "track";
            if (Regex.IsMatch(low, @"\b(playlist|mix|mixtape|essentials|radio)\b")) wantKind = "playlist";
            else if (Regex.IsMatch(low, @"\b(album|lp|ep)\b")) wantKind = "album";

            string clean = Regex.Replace(q, @"\b(on\s+spotify|spotify|play)\b", " ", RegexOptions.IgnoreCase);
            if (wantKind == "playlist") clean = Regex.Replace(clean, @"\b(playlist)\b", " ", RegexOptions.IgnoreCase);
            clean = Regex.Replace(clean, @"\s+", " ").Trim();
            if (clean.Length == 0) clean = q;

            string html = HttpGetString("https://lite.duckduckgo.com/lite/?q=" + Uri.EscapeDataString("site:open.spotify.com/" + wantKind + " " + clean), 2000);
            if (!string.IsNullOrEmpty(html))
            {
                string pattern = @"open\.spotify\.com(?:%2[fF]|/)(?:intl-[a-z-]+(?:%2[fF]|/))?(track|playlist|album)(?:%2[fF]|/)([A-Za-z0-9]{22})";
                Match m = Regex.Match(html, pattern, RegexOptions.IgnoreCase);
                if (m.Success)
                {
                    kind = m.Groups[1].Value.ToLowerInvariant();
                    string id = m.Groups[2].Value;
                    webUrl = "https://open.spotify.com/" + kind + "/" + id;
                    return "spotify:" + kind + ":" + id;
                }
            }

            kind = wantKind;
            webUrl = "https://open.spotify.com/search/" + Uri.EscapeDataString(clean);
            return null;
        }

        internal static string ResolveSpotifyTrackUri(string query)
        {
            string kind, web;
            return ResolveSpotifyUri(query, out kind, out web);
        }

        static IntPtr FindSpotifyWindow()
        {
            RECT r;
            return FindMainSpotifyWindow(out r);
        }

        static IntPtr FindMainSpotifyWindow(out RECT winRect)
        {
            IntPtr best = IntPtr.Zero;
            RECT bestRect = new RECT();
            foreach (TopWindowInfo w in EnumTopWindows())
            {
                if (!string.Equals(w.ProcessName, "Spotify", StringComparison.OrdinalIgnoreCase)) continue;
                var cls = new StringBuilder(64);
                GetClassName(w.Hwnd, cls, cls.Capacity);
                if (cls.ToString() == "#32770") continue;
                RECT rc;
                if (GetWindowRect(w.Hwnd, out rc) && (rc.Right - rc.Left) > 400 && (rc.Bottom - rc.Top) > 300)
                {
                    best = w.Hwnd;
                    bestRect = rc;
                    break;
                }
            }
            winRect = bestRect;
            return best;
        }

        static void CloseAnySpotifyNotRespondingDialog()
        {
            foreach (TopWindowInfo w in EnumTopWindows())
            {
                if (!string.Equals(w.ProcessName, "Spotify", StringComparison.OrdinalIgnoreCase)) continue;
                var cls = new StringBuilder(64);
                GetClassName(w.Hwnd, cls, cls.Capacity);
                if (cls.ToString() == "#32770")
                {
                    try { PostMessage(w.Hwnd, 0x0010, IntPtr.Zero, IntPtr.Zero); } catch { }
                }
            }
        }

        static string GetSpotifyExecutablePath()
        {
            string alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\Spotify.exe");
            if (File.Exists(alias)) return alias;
            string roaming = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Spotify\Spotify.exe");
            if (File.Exists(roaming)) return roaming;
            return null;
        }

        static string GetWindowTitleText(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return "";
            int len = GetWindowTextLength(hwnd);
            if (len <= 0) return "";
            var sb = new StringBuilder(len + 1);
            GetWindowText(hwnd, sb, sb.Capacity);
            return sb.ToString().Trim();
        }

        static bool IsSpotifyTitlePlaying(string title)
        {
            if (string.IsNullOrWhiteSpace(title)) return false;
            string t = title.Trim();
            if (string.Equals(t, "Spotify", StringComparison.OrdinalIgnoreCase)) return false;
            if (string.Equals(t, "Spotify Free", StringComparison.OrdinalIgnoreCase)) return false;
            if (string.Equals(t, "Spotify Premium", StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        static bool HasSpotifySearchUia(IntPtr hwnd, out AutomationElement searchBox)
        {
            searchBox = null;
            if (hwnd == IntPtr.Zero) return false;
            try
            {
                AutomationElement root = AutomationElement.FromHandle(hwnd);
                if (root == null) return false;
                AutomationElement box = root.FindFirst(
                    TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ComboBox));
                if (box != null)
                {
                    searchBox = box;
                    return true;
                }
            }
            catch { }
            return false;
        }

        static void ClickScreenCenter(System.Windows.Rect br)
        {
            if (br.IsEmpty || br.Width <= 0 || br.Height <= 0) return;
            int cx = (int)Math.Round(br.Left + br.Width / 2.0);
            int cy = (int)Math.Round(br.Top + br.Height / 2.0);
            SetCursorPos(cx, cy);
            Thread.Sleep(40);
            mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
            mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
        }

        static bool InvokeOrClickElement(AutomationElement el)
        {
            if (el == null) return false;
            try
            {
                object patObj;
                if (el.TryGetCurrentPattern(InvokePattern.Pattern, out patObj))
                {
                    ((InvokePattern)patObj).Invoke();
                    return true;
                }
            }
            catch { }
            try
            {
                ClickScreenCenter(el.Current.BoundingRectangle);
                return true;
            }
            catch { }
            return false;
        }

        static IntPtr FindChromeRenderWidget(IntPtr parent)
        {
            IntPtr found = IntPtr.Zero;
            EnumChildWindows(parent, (h, lp) =>
            {
                var cls = new StringBuilder(128);
                GetClassName(h, cls, cls.Capacity);
                if (cls.ToString().IndexOf("Chrome_RenderWidgetHostHWND", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    found = h;
                    return false;
                }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

        static void PostTypeSearchQuery(IntPtr spHwnd, AutomationElement searchBox, string text)
        {
            if (searchBox == null || string.IsNullOrEmpty(text)) return;
            IntPtr targetHwnd = FindChromeRenderWidget(spHwnd);
            if (targetHwnd == IntPtr.Zero) targetHwnd = spHwnd;

            int existingLen = 0;
            try
            {
                object vpObj;
                if (searchBox.TryGetCurrentPattern(ValuePattern.Pattern, out vpObj))
                {
                    string cur = ((ValuePattern)vpObj).Current.Value ?? "";
                    existingLen = cur.Length;
                }
            }
            catch { }

            try { searchBox.SetFocus(); } catch { }
            Thread.Sleep(260);

            if (existingLen > 0)
            {
                for (int i = 0; i < existingLen + 4; i++)
                {
                    PostMessage(targetHwnd, 0x0100, (IntPtr)0x2E, IntPtr.Zero);
                    PostMessage(targetHwnd, 0x0100, (IntPtr)0x08, IntPtr.Zero);
                    PostMessage(targetHwnd, 0x0101, (IntPtr)0x08, IntPtr.Zero);
                }
                Thread.Sleep(120);
            }

            foreach (char ch in text)
            {
                PostMessage(targetHwnd, 0x0102, (IntPtr)ch, (IntPtr)1);
                Thread.Sleep(12);
            }
            Thread.Sleep(160);
            PostMessage(targetHwnd, 0x0100, (IntPtr)0x0D, (IntPtr)0x001C0001);
            PostMessage(targetHwnd, 0x0102, (IntPtr)0x0D, (IntPtr)0x001C0001);
            PostMessage(targetHwnd, 0x0101, (IntPtr)0x0D, (IntPtr)0xC01C0001);
        }

        static IntPtr EnsureAccessibleSpotifyWindow(out RECT winRect, out AutomationElement searchBox)
        {
            winRect = new RECT();
            searchBox = null;
            CloseAnySpotifyNotRespondingDialog();

            IntPtr hwnd = FindMainSpotifyWindow(out winRect);
            if (hwnd != IntPtr.Zero && HasSpotifySearchUia(hwnd, out searchBox))
                return hwnd;

            string spExe = GetSpotifyExecutablePath();
            foreach (Process p in Process.GetProcessesByName("Spotify"))
            {
                try { p.Kill(); } catch { }
                finally { p.Dispose(); }
            }
            Thread.Sleep(1500);

            if (!string.IsNullOrEmpty(spExe))
                Process.Start(new ProcessStartInfo(spExe, "--force-renderer-accessibility") { UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo("spotify:") { UseShellExecute = true });

            for (int i = 0; i < 30; i++)
            {
                Thread.Sleep(500);
                hwnd = FindMainSpotifyWindow(out winRect);
                if (hwnd != IntPtr.Zero)
                {
                    string t = GetWindowTitleText(hwnd);
                    if ((t.Length > 0 && t != "Spotify") || i >= 10)
                    {
                        if (HasSpotifySearchUia(hwnd, out searchBox))
                        {
                            try
                            {
                                AutomationElement root = AutomationElement.FromHandle(hwnd);
                                var btns = root != null ? root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)) : null;
                                if (btns != null && btns.Count > 25)
                                {
                                    Thread.Sleep(600);
                                    return hwnd;
                                }
                            }
                            catch { }
                        }
                    }
                }
            }
            return FindMainSpotifyWindow(out winRect);
        }

        static bool TrySearchAndPlaySpotify(IntPtr spHwnd, RECT winRect, AutomationElement searchBox, string query, string wantKind, bool hasDirectUri, out string clickedButtonName)
        {
            clickedButtonName = "";
            if (spHwnd == IntPtr.Zero) return false;
            try
            {
                AutomationElement root = AutomationElement.FromHandle(spHwnd);
                if (root == null) return false;

                if (searchBox == null) HasSpotifySearchUia(spHwnd, out searchBox);

                string searchText = Regex.Replace(query ?? "", @"\b(on\s+spotify|spotify|play)\b", " ", RegexOptions.IgnoreCase);
                if (wantKind == "playlist") searchText = Regex.Replace(searchText, @"\b(playlist)\b", " ", RegexOptions.IgnoreCase);
                searchText = Regex.Replace(searchText, @"\s+", " ").Trim();
                if (searchText.Length == 0) searchText = (query ?? "").Trim();
                string searchLow = searchText.ToLowerInvariant();

                if (!hasDirectUri && searchBox != null)
                {
                    PostTypeSearchQuery(spHwnd, searchBox, searchText);
                    Thread.Sleep(2400);
                }

                if (wantKind == "playlist")
                {
                    AutomationElementCollection filterBtns = root.FindAll(
                        TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
                    if (filterBtns != null)
                    {
                        foreach (AutomationElement fb in filterBtns)
                        {
                            try
                            {
                                if (fb.Current.IsOffscreen) continue;
                                if (!string.Equals((fb.Current.Name ?? "").Trim(), "Playlists", StringComparison.OrdinalIgnoreCase)) continue;
                                if (fb.Current.BoundingRectangle.Left < winRect.Left + 260) continue;
                                InvokeOrClickElement(fb);
                                Thread.Sleep(1500);
                                break;
                            }
                            catch { }
                        }
                    }
                }

                string[] tokens = Regex.Split(searchLow, @"[^\p{L}\p{N}]+");
                AutomationElement best = null;
                int bestScore = -1;

                for (int attempt = 0; attempt < 3; attempt++)
                {
                    AutomationElementCollection buttons = root.FindAll(
                        TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
                    if (buttons != null)
                    {
                        foreach (AutomationElement btn in buttons)
                        {
                            string name = "";
                            try { name = (btn.Current.Name ?? "").Trim(); } catch { continue; }
                            if (name.Length == 0) continue;
                            bool offscreen = false;
                            try { offscreen = btn.Current.IsOffscreen; } catch { }
                            if (offscreen) continue;

                            System.Windows.Rect br = System.Windows.Rect.Empty;
                            try { br = btn.Current.BoundingRectangle; } catch { }
                            if (br.IsEmpty || br.Width <= 0 || br.Height <= 0) continue;
                            if (br.Left < winRect.Left + 260) continue;
                            if ((br.Top + br.Height / 2.0) >= (winRect.Bottom > winRect.Top + 160 ? winRect.Bottom - 95 : winRect.Bottom)) continue;

                            string low = name.ToLowerInvariant();
                            bool isPlayWord = low == "play";
                            bool isPlayNamed = low.StartsWith("play ") && !low.StartsWith("play on ") && !low.StartsWith("play queue") && !low.StartsWith("play previous");
                            if (!isPlayWord && !isPlayNamed) continue;

                            int score = isPlayNamed ? 10 : 1;
                            int matchedTokens = 0;
                            foreach (string tk in tokens)
                            {
                                if (tk.Length >= 2 && low.Contains(tk))
                                {
                                    score += 100;
                                    matchedTokens++;
                                }
                            }
                            if (wantKind == "playlist")
                            {
                                if (low.Contains("playlist")) score += 25;
                            }
                            else
                            {
                                if (low.Contains(" by ")) score += 50; // prefer official track row "Play <Track> by <Artist>" over random compilations
                                if (!searchLow.Contains("cover") && low.Contains("cover")) score -= 40;
                                if (!searchLow.Contains("karaoke") && low.Contains("karaoke")) score -= 40;
                                if (!searchLow.Contains("lofi") && low.Contains("lofi")) score -= 30;
                                if (!searchLow.Contains("version") && low.Contains("version")) score -= 25;
                            }
                            if (!hasDirectUri && matchedTokens == 0) continue;

                            if (score > bestScore)
                            {
                                bestScore = score;
                                best = btn;
                            }
                        }
                    }
                    if (best != null) break;
                    Thread.Sleep(700);
                }

                if (best == null) return false;
                try { clickedButtonName = best.Current.Name ?? "Play"; } catch { clickedButtonName = "Play"; }
                return InvokeOrClickElement(best);
            }
            catch (Exception ex) { Program.Log("AddyTools UIA Spotify: " + ex.Message); }
            return false;
        }

        internal static Dictionary<string, object> PlayMediaDirect(string query, string service)
        {
            string q = (query ?? "").Trim();
            string svc = (service ?? "").Trim().ToLowerInvariant();
            if (q.Length == 0)
            {
                if (svc == "spotify") { LaunchAppByName("spotify"); return Ok("Opened Spotify."); }
                return Err("Provide a song, artist, or query.");
            }
            string encoded = Uri.EscapeDataString(q);
            if (svc == "spotify")
            {
                bool hasDesktopSpotify = HasSpotifyProtocolOrInstall();
                string kind, webUrl;
                string spotifyUri = ResolveSpotifyUri(q, out kind, out webUrl);
                if (hasDesktopSpotify)
                {
                    RECT winRect;
                    AutomationElement searchBox;
                    IntPtr spHwnd = EnsureAccessibleSpotifyWindow(out winRect, out searchBox);
                    string titleBefore = GetWindowTitleText(spHwnd);

                    if (spotifyUri != null)
                    {
                        Process.Start(new ProcessStartInfo(spotifyUri) { UseShellExecute = true });
                        Thread.Sleep(1600);
                        spHwnd = FindMainSpotifyWindow(out winRect);
                    }

                    bool uiaClicked = false;
                    string uiaBtn = "";
                    if (spHwnd != IntPtr.Zero)
                    {
                        WinUtil.Focus(spHwnd);
                        uiaClicked = TrySearchAndPlaySpotify(spHwnd, winRect, searchBox, q, kind, spotifyUri != null, out uiaBtn);
                    }

                    string titleAfter = "";
                    bool playing = false;
                    for (int poll = 0; poll < 6; poll++)
                    {
                        Thread.Sleep(450);
                        titleAfter = GetWindowTitleText(spHwnd);
                        playing = IsSpotifyTitlePlaying(titleAfter) && (titleAfter != titleBefore || uiaClicked);
                        if (playing) break;
                    }

                    string finalUri = spotifyUri ?? ("spotify:search:" + encoded);
                    Program.Log("PlayMedia Spotify query='" + q + "' uri=" + finalUri + " uiaClicked=" + uiaClicked + "('" + uiaBtn + "') playing=" + playing + " titleAfter='" + titleAfter + "'");

                    string msg;
                    if (playing && !string.IsNullOrEmpty(titleAfter))
                        msg = "Now playing on Spotify: " + titleAfter + ".";
                    else if (uiaClicked)
                        msg = "Clicked '" + uiaBtn + "' in Spotify for '" + q + "'.";
                    else
                        msg = "Opened Spotify for '" + q + "', but could not find a matching playable result via UIAutomation.";

                    return new Dictionary<string, object>
                    {
                        { "ok", true },
                        { "uri", finalUri },
                        { "kind", kind },
                        { "uiaClicked", uiaClicked },
                        { "uiaButton", uiaBtn },
                        { "playing", playing },
                        { "nowPlayingTitle", titleAfter },
                        { "message", msg }
                    };
                }

                string openWeb = webUrl ?? ("https://open.spotify.com/search/" + encoded);
                Process.Start(new ProcessStartInfo(openWeb) { UseShellExecute = true });
                return new Dictionary<string, object> { { "ok", true }, { "url", openWeb }, { "kind", kind }, { "message", "Opened '" + q + "' in Spotify Web." } };
            }

            string watchUrl = ResolveYouTubeWatchUrl(q);
            Process.Start(new ProcessStartInfo(watchUrl) { UseShellExecute = true });
            bool isDirect = watchUrl != null && watchUrl.IndexOf("/watch?v=", StringComparison.OrdinalIgnoreCase) >= 0;
            return new Dictionary<string, object>
            {
                { "ok", true },
                { "url", watchUrl },
                { "directVideo", isDirect },
                { "message", isDirect ? ("Playing top YouTube video for '" + q + "'.") : ("Opened YouTube search for '" + q + "'.") }
            };
        }

        static string HttpGetString(string url, int timeoutMs)
        {
            try
            {
                try { System.Net.ServicePointManager.SecurityProtocol |= (System.Net.SecurityProtocolType)3072 | (System.Net.SecurityProtocolType)12288; }
                catch { try { System.Net.ServicePointManager.SecurityProtocol |= (System.Net.SecurityProtocolType)3072; } catch { } }
                var req = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(url);
                req.Method = "GET";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate;
                req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
                req.Headers.Add("Accept-Language", "en-US,en;q=0.9");
                using (var resp = (System.Net.HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return sr.ReadToEnd();
            }
            catch { return null; }
        }

        sealed class TopWindowInfo
        {
            public IntPtr Hwnd;
            public uint Pid;
            public string ProcessName;
            public string Title;
        }

        static List<TopWindowInfo> EnumTopWindows()
        {
            var list = new List<TopWindowInfo>();
            int myPid;
            using (Process me = Process.GetCurrentProcess()) myPid = me.Id;
            EnumWindows((hWnd, lp) =>
            {
                if (!IsWindowVisible(hWnd)) return true;
                int ex = GetWindowLong(hWnd, -20); // GWL_EXSTYLE
                if ((ex & 0x00000080) != 0) return true; // WS_EX_TOOLWINDOW
                int cloaked = 0;
                try { if (DwmGetWindowAttribute(hWnd, 14, out cloaked, 4) == 0 && cloaked != 0) return true; } catch { }
                int len = GetWindowTextLength(hWnd);
                if (len <= 0) return true;
                var sb = new StringBuilder(len + 1);
                GetWindowText(hWnd, sb, sb.Capacity);
                string title = sb.ToString().Trim();
                if (title.Length == 0) return true;

                uint pid;
                GetWindowThreadProcessId(hWnd, out pid);
                if ((int)pid == myPid) return true;

                string pname = "";
                try { using (Process p = Process.GetProcessById((int)pid)) pname = p.ProcessName ?? ""; } catch { }
                if (string.Equals(pname, "Progman", StringComparison.OrdinalIgnoreCase)) return true;
                var cls = new StringBuilder(64);
                GetClassName(hWnd, cls, cls.Capacity);
                string c = cls.ToString();
                if (c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd" || c == "Progman" || c == "WorkerW") return true;

                list.Add(new TopWindowInfo { Hwnd = hWnd, Pid = pid, ProcessName = pname, Title = title });
                return true;
            }, IntPtr.Zero);
            return list;
        }

        static string Flat(string s)
        {
            return Regex.Replace((s ?? "").ToLowerInvariant(), @"[^\p{L}\p{N}]", "");
        }

        static List<TopWindowInfo> MatchTopWindows(string query)
        {
            string want = Flat(query);
            var scored = new List<KeyValuePair<int, TopWindowInfo>>();
            if (want.Length == 0) return new List<TopWindowInfo>();
            foreach (TopWindowInfo w in EnumTopWindows())
            {
                string pn = Flat(w.ProcessName);
                string wt = Flat(w.Title);
                if (pn == "applicationframehost") pn = ""; // match UWP by real title!
                int score = 0;
                if (pn == want || wt == want) score = 1000;
                else if ((pn.Length > 0 && pn.StartsWith(want)) || wt.StartsWith(want)) score = 800;
                else if ((pn.Length > 0 && pn.Contains(want)) || wt.Contains(want)) score = 600;
                else if (want.Length >= 3 && (pn.Length > 0 && want.Contains(pn))) score = 450;
                if (score > 0) scored.Add(new KeyValuePair<int, TopWindowInfo>(score, w));
            }
            return scored.OrderByDescending(x => x.Key).Select(x => x.Value).ToList();
        }

        static bool IsOwnOrShellWindow(IntPtr hWnd)
        {
            if (hWnd == IntPtr.Zero) return true;
            uint pid;
            GetWindowThreadProcessId(hWnd, out pid);
            using (Process me = Process.GetCurrentProcess()) if ((int)pid == me.Id) return true;
            var cls = new StringBuilder(64);
            GetClassName(hWnd, cls, cls.Capacity);
            string c = cls.ToString();
            return c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd" || c == "Progman" || c == "WorkerW";
        }

        internal static Dictionary<string, object> CloseApplicationByName(string query)
        {
            string q = (query ?? "").Trim();
            if (q.Length == 0) return Err("Missing application name.");
            string low = q.ToLowerInvariant();
            if (low == "this app" || low == "this window" || low == "current app" || low == "current window" || low == "active window" || low == "this" || low == "it")
            {
                IntPtr fg = GetForegroundWindow();
                if (IsOwnOrShellWindow(fg))
                {
                    var top = EnumTopWindows();
                    fg = top.Count > 0 ? top[0].Hwnd : IntPtr.Zero;
                }
                if (fg == IntPtr.Zero) return Err("No active application window found to close.");
                PostMessage(fg, 0x0010, IntPtr.Zero, IntPtr.Zero);
                return Ok("Closed the current active window.");
            }

            int closed = 0;
            var seenHwnds = new HashSet<IntPtr>();
            string firstTitle = "";
            foreach (TopWindowInfo w in MatchTopWindows(q))
            {
                if (seenHwnds.Add(w.Hwnd))
                {
                    if (firstTitle.Length == 0) firstTitle = w.Title;
                    if (PostMessage(w.Hwnd, 0x0010, IntPtr.Zero, IntPtr.Zero)) closed++;
                }
            }
            var procs = FindProcesses(q);
            foreach (Process p in procs)
            {
                try
                {
                    if (p.MainWindowHandle != IntPtr.Zero && seenHwnds.Add(p.MainWindowHandle) && p.CloseMainWindow())
                    {
                        if (firstTitle.Length == 0) firstTitle = p.ProcessName;
                        closed++;
                    }
                }
                catch { }
                finally { p.Dispose(); }
            }
            return closed > 0
                ? Ok("Closed " + (firstTitle.Length > 0 ? firstTitle : q) + " (" + closed + " window(s)).")
                : Err("No open window matched '" + q + "'.");
        }

        static bool FocusTopWindow(string query)
        {
            var hits = MatchTopWindows(query);
            if (hits.Count == 0) return false;
            WinUtil.Focus(hits[0].Hwnd);
            return true;
        }

        internal static Dictionary<string, object> SwitchToAppByName(string appName)
        {
            string q = (appName ?? "").Trim();
            if (q.Length == 0) return Err("Missing application name.");
            var hits = MatchTopWindows(q);
            if (hits.Count > 0)
            {
                WinUtil.Focus(hits[0].Hwnd);
                return Ok("Switched to " + hits[0].Title + ".");
            }
            string opened = LaunchAppByName(q);
            return opened != null ? Ok("Focused " + opened + ".") : Err("Could not find open window or app matching '" + q + "'.");
        }

        static void SendHotkey(byte mod1, byte mod2, byte vk)
        {
            try
            {
                if (mod1 != 0) NativeMethods.keybd_event(mod1, 0, 0, UIntPtr.Zero);
                if (mod2 != 0) NativeMethods.keybd_event(mod2, 0, 0, UIntPtr.Zero);
                NativeMethods.keybd_event(vk, 0, 0, UIntPtr.Zero);
                NativeMethods.keybd_event(vk, 0, 2, UIntPtr.Zero);
            }
            finally
            {
                if (mod2 != 0) NativeMethods.keybd_event(mod2, 0, 2, UIntPtr.Zero);
                if (mod1 != 0) NativeMethods.keybd_event(mod1, 0, 2, UIntPtr.Zero);
            }
        }

        internal static Dictionary<string, object> RunTabAndAppControl(string action, string value)
        {
            string act = (action ?? "").Trim().ToLowerInvariant();
            if (act.Length == 0) return Err("Missing control action.");
            const byte VK_CONTROL = 0x11, VK_SHIFT = 0x10, VK_MENU = 0x12, VK_TAB = 0x09;
            switch (act)
            {
                case "new_tab": SendHotkey(VK_CONTROL, 0, (byte)'T'); return Ok("Opened new tab.");
                case "close_tab": SendHotkey(VK_CONTROL, 0, (byte)'W'); return Ok("Closed current tab.");
                case "next_tab": SendHotkey(VK_CONTROL, 0, VK_TAB); return Ok("Switched to next tab.");
                case "prev_tab": SendHotkey(VK_CONTROL, VK_SHIFT, VK_TAB); return Ok("Switched to previous tab.");
                case "reopen_tab": SendHotkey(VK_CONTROL, VK_SHIFT, (byte)'T'); return Ok("Reopened closed tab.");
                case "refresh": SendHotkey(VK_CONTROL, 0, (byte)'R'); return Ok("Refreshed page.");
                case "go_back": SendHotkey(VK_MENU, 0, 0x25); return Ok("Went back.");
                case "go_forward": SendHotkey(VK_MENU, 0, 0x27); return Ok("Went forward.");
                case "zoom_in": SendHotkey(VK_CONTROL, 0, 0xBB); return Ok("Zoomed in.");
                case "zoom_out": SendHotkey(VK_CONTROL, 0, 0xBD); return Ok("Zoomed out.");
                case "zoom_reset": SendHotkey(VK_CONTROL, 0, (byte)'0'); return Ok("Reset zoom.");
                case "find": SendHotkey(VK_CONTROL, 0, (byte)'F'); return Ok("Opened find box.");
                case "save": SendHotkey(VK_CONTROL, 0, (byte)'S'); return Ok("Triggered save.");
                case "select_all": SendHotkey(VK_CONTROL, 0, (byte)'A'); return Ok("Selected all.");
                case "copy": SendHotkey(VK_CONTROL, 0, (byte)'C'); return Ok("Copied selection.");
                case "paste": SendHotkey(VK_CONTROL, 0, (byte)'V'); return Ok("Pasted clipboard.");
                case "undo": SendHotkey(VK_CONTROL, 0, (byte)'Z'); return Ok("Undid last action.");
                case "switch_tab_number":
                {
                    int n;
                    if (!int.TryParse((value ?? "").Trim(), out n) || n < 1 || n > 9)
                        return Err("Specify a tab number from 1 to 9.");
                    SendHotkey(VK_CONTROL, 0, (byte)('0' + n));
                    return Ok("Switched to tab " + n + ".");
                }
                default:
                    return Err("Unknown tab_and_app_control action '" + act + "'.");
            }
        }

        static Dictionary<string, object> TypeTextIntoFocus(string text, bool pressEnter)
        {
            if (text == null || text.Length == 0) return Err("Missing text to type.");
            RunSta(() => { Clipboard.SetText(text); return ""; });
            Thread.Sleep(45);
            SendHotkey(0x11, 0, (byte)'V');
            if (pressEnter)
            {
                Thread.Sleep(35);
                SendVk(0x0D);
            }
            return Ok("Typed text into active field" + (pressEnter ? " and pressed Enter." : "."));
        }

        internal static Dictionary<string, object> OpenSystemUtility(string utility)
        {
            string u = Regex.Replace((utility ?? "").Trim().ToLowerInvariant(), @"[\s-]+", "_");
            string target = null;
            string args = null;
            string label = utility;
            switch (u)
            {
                case "wifi": case "wifi_settings": target = "ms-settings:network-wifi"; label = "Wi-Fi Settings"; break;
                case "bluetooth": case "bluetooth_settings": target = "ms-settings:bluetooth"; label = "Bluetooth Settings"; break;
                case "display": case "display_settings": target = "ms-settings:display"; label = "Display Settings"; break;
                case "sound": case "audio": case "sound_settings": target = "ms-settings:sound"; label = "Sound Settings"; break;
                case "battery": case "power": case "battery_settings": target = "ms-settings:batterysaver"; label = "Battery Settings"; break;
                case "windows_update": case "update": target = "ms-settings:windowsupdate"; label = "Windows Update"; break;
                case "apps": case "apps_features": target = "ms-settings:appsfeatures"; label = "Installed Apps"; break;
                case "task_manager": case "taskmgr": target = "taskmgr.exe"; label = "Task Manager"; break;
                case "control_panel": target = "control.exe"; label = "Control Panel"; break;
                case "device_manager": target = "devmgmt.msc"; label = "Device Manager"; break;
                case "file_explorer": case "explorer": target = "explorer.exe"; label = "File Explorer"; break;
                case "downloads": target = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"); label = "Downloads"; break;
                case "desktop": target = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory); label = "Desktop"; break;
                case "documents": target = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments); label = "Documents"; break;
                case "powershell": target = "powershell.exe"; label = "PowerShell"; break;
                case "terminal": target = "wt.exe"; label = "Windows Terminal"; break;
                case "snipping_tool": target = "ms-screenclip:"; label = "Snipping Tool"; break;
                default: return Err("Unknown utility '" + utility + "'.");
            }
            try
            {
                Process.Start(args == null ? new ProcessStartInfo(target) { UseShellExecute = true } : new ProcessStartInfo(target, args) { UseShellExecute = true });
                return Ok("Opened " + label + ".");
            }
            catch (Exception ex) { return Err("Could not open " + label + ": " + ex.Message); }
        }

        static Dictionary<string, object> FastWebSearch(string query)
        {
            string q = (query ?? "").Trim();
            if (q.Length == 0) return Err("Missing search query.");
            var results = new List<Dictionary<string, object>>();
            string summary = "";

            string apiKey = SecretsStore.Get(SecretsStore.GeminiApiKey);
            if (!string.IsNullOrEmpty(apiKey))
            {
                try
                {
                    try { System.Net.ServicePointManager.SecurityProtocol |= (System.Net.SecurityProtocolType)3072 | (System.Net.SecurityProtocolType)12288; }
                    catch { try { System.Net.ServicePointManager.SecurityProtocol |= (System.Net.SecurityProtocolType)3072; } catch { } }
                    var jss = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
                    var payload = new Dictionary<string, object>
                    {
                        { "contents", new object[] { new Dictionary<string, object> { { "parts", new object[] { new Dictionary<string, object> { { "text", "Answer concisely with live facts in 1-2 short sentences: " + q } } } } } } },
                        { "tools", new object[] { new Dictionary<string, object> { { "google_search", new Dictionary<string, object>() } } } }
                    };
                    var req = (System.Net.HttpWebRequest)System.Net.WebRequest.Create("https://generativelanguage.googleapis.com/v1beta/models/gemini-2.5-flash:generateContent?key=" + Uri.EscapeDataString(apiKey));
                    req.Method = "POST";
                    req.ContentType = "application/json";
                    req.Timeout = 7000;
                    byte[] body = Encoding.UTF8.GetBytes(jss.Serialize(payload));
                    using (var s = req.GetRequestStream()) s.Write(body, 0, body.Length);
                    using (var resp = (System.Net.HttpWebResponse)req.GetResponse())
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        var root = jss.DeserializeObject(sr.ReadToEnd()) as Dictionary<string, object>;
                        object candsObj;
                        if (root != null && root.TryGetValue("candidates", out candsObj))
                        {
                            var cands = candsObj as object[];
                            if (cands != null && cands.Length > 0)
                            {
                                var c0 = cands[0] as Dictionary<string, object>;
                                object contentObj;
                                if (c0 != null && c0.TryGetValue("content", out contentObj))
                                {
                                    var ct = contentObj as Dictionary<string, object>;
                                    object partsObj;
                                    if (ct != null && ct.TryGetValue("parts", out partsObj))
                                    {
                                        var parts = partsObj as object[];
                                        if (parts != null)
                                        {
                                            foreach (object pObj in parts)
                                            {
                                                var pd = pObj as Dictionary<string, object>;
                                                object tObj;
                                                if (pd != null && pd.TryGetValue("text", out tObj) && tObj is string)
                                                    summary += (string)tObj;
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                    summary = (summary ?? "").Trim();
                    if (summary.Length > 0)
                        return new Dictionary<string, object> { { "ok", true }, { "summary", summary }, { "results", results.ToArray() }, { "message", summary } };
                }
                catch (Exception ex) { Program.Log("AddyTools FastWebSearch Gemini: " + ex.Message); }
            }

            try
            {
                string ddgJson = HttpGetString("https://api.duckduckgo.com/?q=" + Uri.EscapeDataString(q) + "&format=json&no_html=1&skip_disambig=1", 4000);
                if (!string.IsNullOrEmpty(ddgJson))
                {
                    var d = new System.Web.Script.Serialization.JavaScriptSerializer().DeserializeObject(ddgJson) as Dictionary<string, object>;
                    if (d != null)
                    {
                        string abs = d.ContainsKey("AbstractText") ? Convert.ToString(d["AbstractText"]) : "";
                        string absUrl = d.ContainsKey("AbstractURL") ? Convert.ToString(d["AbstractURL"]) : "";
                        string ans = d.ContainsKey("Answer") ? Convert.ToString(d["Answer"]) : "";
                        if (!string.IsNullOrWhiteSpace(ans)) summary = ans;
                        else if (!string.IsNullOrWhiteSpace(abs))
                        {
                            summary = abs.Length > 360 ? abs.Substring(0, 360) + "..." : abs;
                            if (!string.IsNullOrWhiteSpace(absUrl)) results.Add(new Dictionary<string, object> { { "title", "Summary" }, { "snippet", summary }, { "url", absUrl } });
                        }
                    }
                }
            }
            catch { }

            if (summary.Length == 0 && results.Count == 0)
            {
                try
                {
                    string wiki = HttpGetString("https://en.wikipedia.org/w/api.php?action=opensearch&search=" + Uri.EscapeDataString(q) + "&limit=3&format=json", 4000);
                    if (!string.IsNullOrEmpty(wiki))
                    {
                        var arr = new System.Web.Script.Serialization.JavaScriptSerializer().DeserializeObject(wiki) as object[];
                        if (arr != null && arr.Length >= 4)
                        {
                            var titles = arr[1] as object[];
                            var urls = arr[3] as object[];
                            if (titles != null && urls != null)
                            {
                                for (int i = 0; i < titles.Length && i < urls.Length; i++)
                                {
                                    string t = Convert.ToString(titles[i]);
                                    string u = Convert.ToString(urls[i]);
                                    if (!string.IsNullOrWhiteSpace(t))
                                        results.Add(new Dictionary<string, object> { { "title", t }, { "url", u } });
                                }
                            }
                        }
                    }
                }
                catch { }
            }

            if (summary.Length == 0 && results.Count == 0)
            {
                string html = HttpGetString("https://lite.duckduckgo.com/lite/?q=" + Uri.EscapeDataString(q), 4500);
                if (!string.IsNullOrEmpty(html))
                {
                    MatchCollection matches = Regex.Matches(html, @"class=['""]result-link['""][^>]*href=['""]([^'""]+)['""][^>]*>(.*?)</a>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
                    foreach (Match m in matches)
                    {
                        string href = System.Net.WebUtility.HtmlDecode(m.Groups[1].Value);
                        string title = Regex.Replace(System.Net.WebUtility.HtmlDecode(m.Groups[2].Value), "<.*?>", "").Trim();
                        if (title.Length > 0) results.Add(new Dictionary<string, object> { { "title", title }, { "url", href } });
                        if (results.Count >= 4) break;
                    }
                }
            }

            if (summary.Length == 0 && results.Count == 0)
                return Err("No instant web results returned for '" + q + "'.");
            return new Dictionary<string, object>
            {
                { "ok", true },
                { "summary", summary },
                { "results", results.ToArray() },
                { "message", summary.Length > 0 ? summary : ("Found " + results.Count + " web result(s) for '" + q + "'.") }
            };
        }

        static List<Process> FindProcesses(string query)
        {
            string want = Regex.Replace(query.ToLowerInvariant(), @"[^\p{L}\p{N}]", "");
            var list = new List<Process>();
            int myPid;
            using (Process me = Process.GetCurrentProcess()) myPid = me.Id;
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id == myPid || p.MainWindowHandle == IntPtr.Zero) { p.Dispose(); continue; }
                    string pn = Regex.Replace(p.ProcessName.ToLowerInvariant(), @"[^\p{L}\p{N}]", "");
                    string wt = Regex.Replace((p.MainWindowTitle ?? "").ToLowerInvariant(), @"[^\p{L}\p{N}]", "");
                    if ((want.Length > 1 && (pn.Contains(want) || wt.Contains(want))))
                        list.Add(p);
                    else p.Dispose();
                }
                catch { try { p.Dispose(); } catch { } }
            }
            return list;
        }

        static void RunUi(Action action)
        {
            DockForm d = DockForm.Instance;
            if (d != null && !d.IsDisposed && d.IsHandleCreated)
            {
                try { d.BeginInvoke(action); return; } catch { }
            }
            action();
        }

        static T RunSta<T>(Func<T> fn)
        {
            if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA) return fn();
            T result = default(T);
            Exception error = null;
            var t = new Thread(() => { try { result = fn(); } catch (Exception ex) { error = ex; } }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join(4000);
            if (error != null) throw error;
            return result;
        }

        static Dictionary<string, object> Ok(string msg) { return new Dictionary<string, object> { { "ok", true }, { "message", msg } }; }
        static Dictionary<string, object> Err(string msg) { return new Dictionary<string, object> { { "ok", false }, { "message", msg } }; }

        static string Str(Dictionary<string, object> d, string key)
        {
            object v;
            return d != null && d.TryGetValue(key, out v) && v != null ? Convert.ToString(v) : "";
        }

        static bool? OptBool(Dictionary<string, object> d, string key)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return null;
            if (v is bool) return (bool)v;
            bool b;
            return bool.TryParse(Convert.ToString(v), out b) ? (bool?)b : null;
        }

        static int? OptInt(Dictionary<string, object> d, string key)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return null;
            try { return Convert.ToInt32(v); } catch { return null; }
        }
    }
}
