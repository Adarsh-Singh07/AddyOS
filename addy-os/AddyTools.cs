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
                Decl("remember_fact", "Save a persistent preference, note, project detail, or user fact into long-term MEMORY.md.",
                    Props(
                        Prop("category", "string", "Short category label such as Preferences, Projects, or Facts."),
                        Prop("fact", "string", "Concise single-line fact or preference to remember.")
                    ), new[] { "fact" }, !compatible),

                Decl("forget_fact", "Remove matching saved facts or entries from long-term MEMORY.md.",
                    Props(Prop("topic", "string", "Keyword or phrase identifying the memory line(s) to forget.")),
                    new[] { "topic" }, !compatible),

                Decl("set_volume", "Set the Windows master output volume (0-100) or mute/unmute sound.",
                    Props(
                        Prop("level", "integer", "Target volume percentage from 0 to 100."),
                        Prop("mute", "boolean", "Optional true to mute or false to unmute.")
                    ), null, !compatible),

                Decl("set_brightness", "Set the main display brightness percentage (0-100).",
                    Props(Prop("level", "integer", "Target brightness percentage from 0 to 100.")),
                    new[] { "level" }, !compatible),

                Decl("toggle_dark_mode", "Turn Windows and AddyOS Dark Mode on or off, or toggle if omitted.",
                    Props(Prop("enabled", "boolean", "True for Dark Mode, false for Light Mode. Omit to toggle.")), null, !compatible),

                Decl("toggle_dnd", "Turn Do Not Disturb / Focus mode on or off, optionally with a duration in minutes.",
                    Props(
                        Prop("enabled", "boolean", "True to enable Do Not Disturb, false to turn it off. Omit to toggle."),
                        Prop("minutes", "integer", "Optional auto-end duration in minutes.")
                    ), null, !compatible),

                Decl("toggle_radio", "Turn Wi-Fi or Bluetooth radio on or off.",
                    Props(
                        Prop("device", "string", "Either wifi or bluetooth."),
                        Prop("enabled", "boolean", "True to turn on, false to turn off.")
                    ), new[] { "device", "enabled" }, !compatible),

                Decl("get_system_status", "Read live system telemetry: CPU, RAM, battery, volume, brightness, Dark Mode, DND, Wi-Fi, Bluetooth, active timer, and reminder count.",
                    null, null, !compatible),

                Decl("power_action", "Lock the workstation, put the PC to sleep, restart, or shut down. Requires confirmed=true after asking the user explicitly.",
                    Props(
                        Prop("action", "string", "One of lock, sleep, restart, shutdown."),
                        Prop("confirmed", "boolean", "Must be true only after the user explicitly confirms the power action.")
                    ), new[] { "action" }, !compatible),

                Decl("open_application", "Launch an installed Windows app, browser, utility, or Start Menu entry by name.",
                    Props(Prop("name", "string", "Application name, e.g. Chrome, Notepad, Calculator, VS Code, Terminal, Settings.")),
                    new[] { "name" }, !compatible),

                Decl("close_application", "Politely close a running application window by process or app name. Ask user confirmation for unsaved-work apps unless confirmed=true.",
                    Props(
                        Prop("name", "string", "Application or process name."),
                        Prop("confirmed", "boolean", "Set true once the user confirms closing the application.")
                    ), new[] { "name" }, !compatible),

                Decl("search_files", "Search indexed local user files and folders via Windows Search.",
                    Props(Prop("query", "string", "Filename or keywords to search for.")),
                    new[] { "query" }, !compatible),

                Decl("open_url", "Open an https:// or http:// URL in the user's default web browser.",
                    Props(Prop("url", "string", "Full http or https URL to open.")),
                    new[] { "url" }, !compatible),

                Decl("window_action", "Control the active foreground desktop window: minimize, maximize, restore, close, snap_left, or snap_right.",
                    Props(Prop("action", "string", "One of minimize, maximize, restore, close, snap_left, snap_right.")),
                    new[] { "action" }, !compatible),

                Decl("set_timer", "Start or cancel a countdown timer on the Dynamic Island and Desktop widget.",
                    Props(
                        Prop("action", "string", "Either start or cancel."),
                        Prop("seconds", "integer", "Duration in seconds when action is start.")
                    ), new[] { "action" }, !compatible),

                Decl("set_reminder", "Add a new reminder or list current open reminders.",
                    Props(
                        Prop("action", "string", "Either add or list."),
                        Prop("text", "string", "Reminder text (can include natural dates/times like tomorrow 9am) when action is add.")
                    ), new[] { "action" }, !compatible),

                Decl("get_weather", "Read the current cached weather forecast from AddyOS.", null, null, !compatible),

                Decl("take_screenshot", "Capture a screenshot of the current screen using AddyOS ScreenCapture.", null, null, !compatible),

                Decl("clipboard_tool", "Read the current clipboard text or copy new text to the clipboard.",
                    Props(
                        Prop("action", "string", "Either read or write."),
                        Prop("text", "string", "Text to copy into the clipboard when action is write.")
                    ), new[] { "action" }, !compatible),

                Decl("calculate_or_convert", "Evaluate arithmetic expressions, math functions, or unit/currency conversions offline.",
                    Props(Prop("expression", "string", "Math expression or unit conversion, e.g. '15% of 480' or '120 km in miles'.")),
                    new[] { "expression" }, !compatible),

                Decl("inspect_screen", "Capture a fresh screenshot frame of the user's primary display and stream it to this live session so you can see what is on screen.",
                    Props(Prop("focus", "string", "Optional note on what to look at on screen.")), null, !compatible)
            };

            if (compatible)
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
                    if (string.IsNullOrWhiteSpace(fact)) return Err("Missing fact.");
                    AddyMemory.AppendMemoryFact(cat, fact);
                    return Ok("Saved to MEMORY.md under [" + (string.IsNullOrWhiteSpace(cat) ? "Facts" : cat.Trim()) + "].");
                }

                case "forget_fact":
                {
                    string topic = Str(args, "topic");
                    int count = AddyMemory.ForgetMemoryFact(topic);
                    return Ok(count > 0 ? "Removed " + count + " matching entry(s) from MEMORY.md." : "No matching entry found in MEMORY.md.");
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
                    string query = Str(args, "name");
                    bool confirmed = OptBool(args, "confirmed") ?? false;
                    if (string.IsNullOrWhiteSpace(query)) return Err("Missing application name.");
                    var matches = FindProcesses(query);
                    if (matches.Count == 0) return Err("No running application matched '" + query + "'.");
                    if (!confirmed)
                    {
                        string names = string.Join(", ", matches.Select(p => p.ProcessName).Distinct().Take(4).ToArray());
                        return new Dictionary<string, object>
                        {
                            { "ok", false },
                            { "needs_confirmation", true },
                            { "matched", names },
                            { "message", "Found running: " + names + ". Confirm with the user before closing so unsaved work isn't lost, then call with confirmed=true." }
                        };
                    }
                    int closed = 0;
                    foreach (Process p in matches)
                    {
                        try { if (p.MainWindowHandle != IntPtr.Zero && p.CloseMainWindow()) closed++; }
                        catch { }
                        finally { p.Dispose(); }
                    }
                    return Ok(closed > 0 ? "Sent close request to " + closed + " window(s)." : "No closable main windows found.");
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
                    if (act == "list")
                    {
                        var open = IslandNotes.Items.Take(10).Select(n => n.Text + (string.IsNullOrEmpty(n.When) ? "" : " (" + n.When + ")")).ToArray();
                        return new Dictionary<string, object> { { "ok", true }, { "reminders", open }, { "message", open.Length == 0 ? "No reminders." : open.Length + " reminder(s)." } };
                    }
                    string text = Str(args, "text");
                    if (string.IsNullOrWhiteSpace(text)) return Err("Missing reminder text.");
                    string addedMsg = null;
                    RunUi(() =>
                    {
                        IslandNote n = IslandNotes.Parse(text, DateTime.Now);
                        if (n != null && n.Text.StartsWith("to ", StringComparison.OrdinalIgnoreCase)) n.Text = n.Text.Substring(3);
                        IslandNote saved = IslandNotes.Add(n);
                        if (saved != null) addedMsg = saved.Text + (string.IsNullOrEmpty(saved.When) ? "" : " (" + saved.When + ")");
                    });
                    return addedMsg != null ? Ok("Reminder added: " + addedMsg) : Err("Could not save reminder.");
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

        static string LaunchAppByName(string query)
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

                AppDirectory.Build();
                List<KeyValuePair<string, string>> apps;
                lock (AppDirectory.Names) apps = AppDirectory.Apps.ToList();
                Func<string, string> flat = x => Regex.Replace(x.ToLowerInvariant(), @"[^\p{L}\p{N}]", "");
                string want = flat(query);
                var hit = apps.Where(a => want.Length > 0 && flat(a.Key).Contains(want))
                    .OrderBy(a => flat(a.Key) == want ? 0 : flat(a.Key).StartsWith(want) ? 1 : 2)
                    .ThenBy(a => a.Key.Length).FirstOrDefault();
                if (hit.Key == null) return null;
                Pwa.Launch(ShellIcons.AppsFolderPrefix + hit.Value);
                return hit.Key;
            });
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
