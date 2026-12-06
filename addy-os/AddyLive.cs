// Gemini Live native bidirectional audio engine for AddyOS (C# 5 / .NET Framework 4.x).
// Connects via System.Net.WebSockets.ClientWebSocket to gemini-3.8-live (or gemini-3.8-live-extended-thinking).
// Captures 16 kHz mono PCM from the default mic and plays 24 kHz mono PCM natively via winmm.dll.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace AddyOS
{
    enum AddyLiveState
    {
        Idle,
        Connecting,
        Listening,
        Thinking,
        Speaking,
        Error
    }

    static class AddyLive
    {
        public const string DefaultModel = "gemini-4-live";
        public const string ExtendedModel = "gemini-3.8-live-extended-thinking";
        public static readonly string[] Voices = { "Zephyr", "Aoede", "Puck", "Charon", "Kore", "Fenrir" };

        static readonly string[] PreferredLiveOrder = {
            "gemini-4-live",
            "gemini-3.8-live",
            "gemini-2.5-flash-native-audio-preview-09-2025",
            "gemini-3.8-live-extended-thinking",
            "gemini-3.1-flash-live-preview",
            "gemini-2.5-flash-native-audio-latest",
            "gemini-2.5-flash-native-audio-preview-12-2025"
        };

        const string WsEndpoint = "wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent?key=";
        const string ModelsEndpoint = "https://generativelanguage.googleapis.com/v1beta/models?pageSize=100&key=";

        static readonly object gate = new object();
        static readonly object sendGate = new object();
        static readonly object waveGate = new object();
        static readonly float[] waveBins = new float[24];
        static int wavePos;
        static ClientWebSocket ws;
        static CancellationTokenSource cts;
        static WaveInStream mic;
        static WaveOutStream speaker;
        static System.Threading.Timer idleTimer;
        static DateTime lastActivity = DateTime.UtcNow;
        static DateTime lastSpeakerAudio = DateTime.MinValue;
        static volatile AddyLiveState state = AddyLiveState.Idle;
        static volatile float micLevel;
        static volatile float speakerLevel;
        static volatile bool pttHeld;
        static volatile bool micMuted;
        static volatile bool setupDone;
        static string lastError = "";
        static string lastCloseDetail = "";
        static string activeConnectedModel = "";
        static string resumptionHandle = "";
        static string interactionStatus = "IDLE";
        static volatile bool intentionalStop;
        static volatile bool goAwayReconnect;
        static volatile bool lastOpenMic = true;
        static volatile int reconnectAttempts;
        static List<string> cachedLiveModels;
        static DateTime lastModelsFetchUtc = DateTime.MinValue;
        static readonly Dictionary<string, DateTime> quotaCooldowns = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        static System.Diagnostics.Stopwatch connectTimer;
        static System.Diagnostics.Stopwatch textTurnTimer;
        static DateTime lastSpeechDetectedUtc = DateTime.MinValue;
        static bool turnAwaitingFirstByte;
        static bool turnFromSpeech;
        static long lastTurnLatencyMs;
        static bool pendingWakeGreeting;
        static volatile bool dismissScheduled;

        static AddyLive()
        {
            AddyTools.EnsureRegistered();
        }

        public static event Action<AddyLiveState, string> StateChanged;
        public static event Action<string> UserTranscript;
        public static event Action<string> ModelTranscript;
        public static event Action TurnCompleted;
        public static event Action<float> LevelUpdated;
        public static event Action<Dictionary<string, object>> ToolCallReceived;
        public static event Action DismissRequested;

        public static void RequestDismiss(int delayMs)
        {
            if (dismissScheduled) return;
            dismissScheduled = true;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                if (delayMs > 0) Thread.Sleep(delayMs);
                StopSession(true);
                Action d = DismissRequested;
                if (d != null) d();
            });
        }

        public static AddyLiveState CurrentState { get { return state; } }
        public static bool IsActive
        {
            get
            {
                AddyLiveState s = state;
                return s == AddyLiveState.Connecting || s == AddyLiveState.Listening || s == AddyLiveState.Thinking || s == AddyLiveState.Speaking;
            }
        }
        public static string LastError { get { return lastError; } }
        public static float CurrentLevel { get { return Math.Max(micLevel, speakerLevel); } }

        // Validates a Gemini API key and discovers all bidiGenerateContent Live models on the user's account.
        public static void TestConnection(string candidateKey, Action<bool, string> done)
        {
            if (done == null) return;
            string key = string.IsNullOrWhiteSpace(candidateKey) ? SecretsStore.Get(SecretsStore.GeminiApiKey) : candidateKey.Trim();
            if (string.IsNullOrEmpty(key))
            {
                done(false, "Enter or paste a Gemini API key first.");
                return;
            }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072 | (SecurityProtocolType)12288; }
                catch { try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { } }
                string err;
                List<string> live = DiscoverLiveModelsSync(key, out err);
                if (live == null)
                {
                    done(false, err ?? "Could not reach Gemini API.");
                    return;
                }
                SetCfg.Set("addy-working-model", "", false);
                SetCfg.Set("addy-last-good-model", "", false);
                lock (quotaCooldowns) { quotaCooldowns.Clear(); }
                string summary = live.Count > 0 ? string.Join(", ", live.ToArray()) : "none";
                if (summary.Length > 95) summary = summary.Substring(0, 92) + "...";
                done(true, "Connected \u2014 " + live.Count + " Live model(s) discovered: " + summary);
            });
        }

        public static List<string> DiscoverLiveModelsSync(string apiKey, out string errorMsg)
        {
            errorMsg = null;
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(ModelsEndpoint + Uri.EscapeDataString(apiKey));
                req.Method = "GET";
                req.Timeout = 12000;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    string jsonText = reader.ReadToEnd();
                    var root = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 }.DeserializeObject(jsonText) as Dictionary<string, object>;
                    var found = new List<string>();
                    object modelsObj;
                    if (root != null && root.TryGetValue("models", out modelsObj))
                    {
                        var arr = modelsObj as object[];
                        if (arr != null)
                        {
                            foreach (object mo in arr)
                            {
                                var m = mo as Dictionary<string, object>;
                                if (m == null) continue;
                                object methObj;
                                if (!m.TryGetValue("supportedGenerationMethods", out methObj)) continue;
                                var methods = methObj as object[];
                                bool hasBidi = false;
                                if (methods != null)
                                    foreach (object mm in methods) if (string.Equals(Convert.ToString(mm), "bidiGenerateContent", StringComparison.OrdinalIgnoreCase)) { hasBidi = true; break; }
                                if (!hasBidi) continue;
                                string rawName = m.ContainsKey("name") ? Convert.ToString(m["name"]) : "";
                                if (rawName.StartsWith("models/", StringComparison.OrdinalIgnoreCase)) rawName = rawName.Substring(7);
                                if (!string.IsNullOrWhiteSpace(rawName) && !found.Contains(rawName)) found.Add(rawName);
                            }
                        }
                    }
                    var ordered = new List<string>();
                    foreach (string pref in PreferredLiveOrder) if (found.Contains(pref)) ordered.Add(pref);
                    foreach (string f in found) if (!ordered.Contains(f)) ordered.Add(f);
                    lock (gate)
                    {
                        cachedLiveModels = new List<string>(ordered);
                        lastModelsFetchUtc = DateTime.UtcNow;
                    }
                    try
                    {
                        SetCfg.Set("addy-models-cache", string.Join(",", ordered.ToArray()), false);
                        SetCfg.Set("addy-models-cache-utc", DateTime.UtcNow.ToString("o"), false);
                    }
                    catch { }
                    Program.Log("AddyLive discovered " + ordered.Count + " Live models: " + string.Join(", ", ordered.ToArray()));
                    return ordered;
                }
            }
            catch (WebException ex)
            {
                HttpWebResponse resp = ex.Response as HttpWebResponse;
                if (resp != null)
                {
                    string detail = "HTTP " + (int)resp.StatusCode;
                    try
                    {
                        using (var r = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                        {
                            var root = new JavaScriptSerializer().DeserializeObject(r.ReadToEnd()) as Dictionary<string, object>;
                            if (root != null && root.ContainsKey("error"))
                            {
                                var err = root["error"] as Dictionary<string, object>;
                                if (err != null && err.ContainsKey("message")) detail = Convert.ToString(err["message"]);
                            }
                        }
                    }
                    catch { }
                    errorMsg = detail;
                    return null;
                }
                errorMsg = "Network error: " + ex.Message;
                return null;
            }
            catch (Exception ex) { errorMsg = ex.Message; return null; }
        }

        public static List<string> DiscoveredModels()
        {
            lock (gate)
            {
                if (cachedLiveModels != null && cachedLiveModels.Count > 0) return new List<string>(cachedLiveModels);
            }
            string raw = SetCfg.Get("addy-models-cache");
            var list = new List<string>();
            if (!string.IsNullOrWhiteSpace(raw))
            {
                foreach (string s in raw.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string t = s.Trim();
                    if (t.Length > 0 && !list.Contains(t)) list.Add(t);
                }
            }
            if (list.Count == 0) list.AddRange(PreferredLiveOrder);
            return list;
        }

        public static string[] ModelPickerIds()
        {
            var ids = new List<string> { "auto" };
            foreach (string m in DiscoveredModels()) if (!ids.Contains(m)) ids.Add(m);
            return ids.ToArray();
        }

        public static string[] ModelPickerLabels()
        {
            string[] ids = ModelPickerIds();
            var labels = new string[ids.Length];
            for (int i = 0; i < ids.Length; i++)
            {
                if (ids[i] == "auto")
                {
                    string working = SetCfg.Get("addy-working-model");
                    labels[i] = string.IsNullOrWhiteSpace(working) ? "Auto (Best Working Live)" : "Auto (" + working + ")";
                }
                else labels[i] = ids[i];
            }
            return labels;
        }

        public static string ModelSelection
        {
            get
            {
                string raw = (SetCfg.Get("addy-model") ?? "").Trim();
                return raw.Length > 0 ? raw : "auto";
            }
            set
            {
                string v = string.IsNullOrWhiteSpace(value) ? "auto" : value.Trim();
                SetCfg.Set("addy-model", v, false);
                SetCfg.SetBool("addy-thinking", v == ExtendedModel);
            }
        }

        public static void PushWaveform(float lv)
        {
            lock (waveGate)
            {
                waveBins[wavePos] = Math.Max(0.04f, Math.Min(1f, lv));
                wavePos = (wavePos + 1) % waveBins.Length;
            }
        }

        public static void GetWaveform(float[] dst)
        {
            if (dst == null || dst.Length == 0) return;
            lock (waveGate)
            {
                for (int i = 0; i < dst.Length; i++)
                {
                    int idx = (wavePos + i * waveBins.Length / dst.Length) % waveBins.Length;
                    dst[i] = waveBins[idx];
                }
            }
        }

        public static string ActiveModelName { get { return !string.IsNullOrEmpty(activeConnectedModel) ? activeConnectedModel : ModelName; } }
        public static string LastCloseDetail { get { return lastCloseDetail; } }
        public static string MicDeviceName { get { return WaveInStream.DefaultDeviceName(); } }
        public static bool MicMuted { get { return micMuted; } set { micMuted = value; } }
        public static string UiKey { get { return state + "|" + (micMuted ? "m" : "u") + "|" + (int)(CurrentLevel * 10); } }

        public static bool ExtendedThinking
        {
            get { return SetCfg.GetBool("addy-thinking", false) || ModelSelection == ExtendedModel; }
            set
            {
                SetCfg.SetBool("addy-thinking", value);
                if (value) SetCfg.Set("addy-model", ExtendedModel, false);
                else if (ModelSelection == ExtendedModel) SetCfg.Set("addy-model", "auto", false);
            }
        }
        public static string ModelName
        {
            get
            {
                if (!string.IsNullOrEmpty(activeConnectedModel)) return activeConnectedModel;
                string sel = ModelSelection;
                if (sel != "auto") return sel;
                string working = (SetCfg.Get("addy-working-model") ?? "").Trim();
                return working.Length > 0 ? working : DefaultModel;
            }
        }
        public static string VoiceName
        {
            get
            {
                string v = SetCfg.Get("addy-voice");
                return Array.IndexOf(Voices, v) >= 0 ? v : "Zephyr";
            }
            set { SetCfg.Set("addy-voice", value, false); }
        }
        public static bool HeadsetMode
        {
            get { return SetCfg.GetBool("addy-headset", false); }
            set { SetCfg.SetBool("addy-headset", value); }
        }
        public static bool EchoGuardActive { get { return !HeadsetMode; } }
        public static bool PushToTalk
        {
            get { return SetCfg.GetBool("addy-ptt", false); }
            set { SetCfg.SetBool("addy-ptt", value); }
        }
        public static bool GroundingOn
        {
            get { return SetCfg.GetBool("addy-web-grounding", false); }
            set { SetCfg.SetBool("addy-web-grounding", value); }
        }
        public static long LastTurnLatencyMs { get { return lastTurnLatencyMs; } }

        static void MarkTextTurnStart()
        {
            textTurnTimer = System.Diagnostics.Stopwatch.StartNew();
            turnFromSpeech = false;
            turnAwaitingFirstByte = true;
        }

        static void MarkSpeechChunkActive()
        {
            lastSpeechDetectedUtc = DateTime.UtcNow;
            turnFromSpeech = true;
            turnAwaitingFirstByte = true;
        }

        static void RecordFirstResponseIfPending(string kind)
        {
            if (!turnAwaitingFirstByte) return;
            turnAwaitingFirstByte = false;
            long ms = 0;
            if (turnFromSpeech && lastSpeechDetectedUtc != DateTime.MinValue)
                ms = Math.Max(0, (long)(DateTime.UtcNow - lastSpeechDetectedUtc).TotalMilliseconds);
            else if (textTurnTimer != null)
                ms = textTurnTimer.ElapsedMilliseconds;
            lastTurnLatencyMs = ms;
            Program.Log("[TURN] User turn -> first " + kind + " in " + ms + " ms (model=" + activeConnectedModel + ")");
        }

        public static void SetPttHeld(bool held)
        {
            bool was = pttHeld;
            pttHeld = held;
            if (was && !held && IsActive)
            {
                SendJson(new Dictionary<string, object>
                {
                    { "realtimeInput", new Dictionary<string, object> { { "audioStreamEnd", true } } }
                });
            }
        }

        public static string StateLabel()
        {
            switch (state)
            {
                case AddyLiveState.Connecting: return "Connecting to Gemini Live...";
                case AddyLiveState.Listening: return micMuted ? "Mic muted" : (PushToTalk && !pttHeld ? "Hold mic to talk" : "Listening");
                case AddyLiveState.Thinking: return "Thinking...";
                case AddyLiveState.Speaking: return "Speaking";
                case AddyLiveState.Error: return string.IsNullOrEmpty(lastError) ? "Connection error" : lastError;
                default: return AddyWake.IsListening ? "Listening for \"" + AddyMemory.WakePhrase + "\"" : "Ready";
            }
        }

        public static bool StartSession(bool openMic = true)
        {
            string apiKey = SecretsStore.Get(SecretsStore.GeminiApiKey);
            if (string.IsNullOrEmpty(apiKey))
            {
                lastError = "Add your Gemini API key in Settings > Addy.";
                SetState(AddyLiveState.Error, lastError);
                return false;
            }

            StopSession(false);
            AddyWake.SetPaused(true);

            lock (gate)
            {
                intentionalStop = false;
                goAwayReconnect = false;
                reconnectAttempts = 0;
                lastOpenMic = openMic;
                cts = new CancellationTokenSource();
                setupDone = false;
                interactionStatus = "IDLE";
                lastError = "";
                lastActivity = DateTime.UtcNow;
                LastStage = "Connecting";
                connectTimer = System.Diagnostics.Stopwatch.StartNew();
                pendingWakeGreeting = openMic && SetCfg.GetBool("addy-wake-greeting", true);
                dismissScheduled = false;
                SetState(AddyLiveState.Connecting, "Connecting to Gemini Live...");
                CancellationToken token = cts.Token;
                var sessionThread = new Thread(() => ConnectAndRun(apiKey, openMic, token))
                {
                    IsBackground = true,
                    Name = "AddyLiveSession"
                };
                sessionThread.Start();
            }
            return true;
        }

        public static string LastStage = "";

        public static void StopSession(bool resumeWake = true)
        {
            intentionalStop = true;
            goAwayReconnect = false;
            activeConnectedModel = "";
            ClientWebSocket oldWs;
            CancellationTokenSource oldCts;
            WaveInStream oldMic;
            WaveOutStream oldSpeaker;
            System.Threading.Timer oldTimer;
            lock (gate)
            {
                oldWs = ws; ws = null;
                oldCts = cts; cts = null;
                oldMic = mic; mic = null;
                oldSpeaker = speaker; speaker = null;
                oldTimer = idleTimer; idleTimer = null;
                setupDone = false;
                micLevel = 0;
                speakerLevel = 0;
                pttHeld = false;
            }
            if (oldTimer != null) try { oldTimer.Dispose(); } catch { }
            if (oldCts != null) try { oldCts.Cancel(); } catch { }
            if (oldMic != null) try { oldMic.Dispose(); } catch { }
            if (oldSpeaker != null) try { oldSpeaker.Dispose(); } catch { }
            if (oldWs != null)
            {
                try { if (oldWs.State == WebSocketState.Open) oldWs.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None).Wait(400); } catch { }
                try { oldWs.Dispose(); } catch { }
            }
            if (oldCts != null) try { oldCts.Dispose(); } catch { }
            if (state != AddyLiveState.Error) SetState(AddyLiveState.Idle, StateLabel());
            if (resumeWake) AddyWake.SetPaused(false);
        }

        public static void SendText(string text)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) return;
            if (!IsActive)
            {
                if (!StartSession(false)) return;
                // Wait briefly for setupComplete (including fallback discovery) before sending text.
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    DateTime waitUntil = DateTime.UtcNow.AddSeconds(15);
                    while (!setupDone && IsActive && DateTime.UtcNow < waitUntil) Thread.Sleep(40);
                    if (setupDone && IsActive) SendRealtimeText(text);
                });
                return;
            }
            SendRealtimeText(text);
        }

        static void SendRealtimeText(string text)
        {
            lastActivity = DateTime.UtcNow;
            MarkTextTurnStart();
            SetState(AddyLiveState.Thinking, "Thinking...");
            SendJson(new Dictionary<string, object>
            {
                { "realtimeInput", new Dictionary<string, object> { { "text", text } } }
            });
        }

        public static void SendVideoFrame(byte[] jpegBytes)
        {
            if (!setupDone || !IsActive || jpegBytes == null || jpegBytes.Length == 0) return;
            lastActivity = DateTime.UtcNow;
            SendJson(new Dictionary<string, object>
            {
                { "realtimeInput", new Dictionary<string, object>
                    {
                        { "video", new Dictionary<string, object>
                            {
                                { "mimeType", "image/jpeg" },
                                { "data", Convert.ToBase64String(jpegBytes) }
                            }
                        }
                    }
                }
            });
        }

        public static void SendToolResponse(object functionResponses)
        {
            if (!setupDone || !IsActive) return;
            lastActivity = DateTime.UtcNow;
            SendJson(new Dictionary<string, object>
            {
                { "toolResponse", new Dictionary<string, object> { { "functionResponses", functionResponses } } }
            });
        }

        static bool IsQuotaError(string reason)
        {
            if (string.IsNullOrEmpty(reason)) return false;
            string l = reason.ToLowerInvariant();
            return l.Contains("quota") || l.Contains("resource_exhausted") || l.Contains("resource exhausted") || l.Contains("rate limit") || l.Contains("prepayment") || l.Contains("credits are depleted");
        }

        static bool IsCoolingDown(string modelId)
        {
            if (string.IsNullOrWhiteSpace(modelId)) return false;
            lock (quotaCooldowns)
            {
                DateTime until;
                if (!quotaCooldowns.TryGetValue(modelId, out until)) return false;
                if (DateTime.UtcNow < until) return true;
                quotaCooldowns.Remove(modelId);
                return false;
            }
        }

        static List<string> CachedOrFreshModels(string apiKey)
        {
            lock (gate)
            {
                if (cachedLiveModels != null && cachedLiveModels.Count > 0 && (DateTime.UtcNow - lastModelsFetchUtc).TotalHours < 24)
                    return new List<string>(cachedLiveModels);
            }
            string rawUtc = (SetCfg.Get("addy-models-cache-utc") ?? "").Trim();
            string rawCache = (SetCfg.Get("addy-models-cache") ?? "").Trim();
            DateTime savedUtc;
            if (rawCache.Length > 0 && DateTime.TryParse(rawUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out savedUtc)
                && (DateTime.UtcNow - savedUtc.ToUniversalTime()).TotalHours < 24)
            {
                var diskList = DiscoveredModels();
                lock (gate)
                {
                    cachedLiveModels = new List<string>(diskList);
                    lastModelsFetchUtc = savedUtc.ToUniversalTime();
                }
                return diskList;
            }
            string err;
            return DiscoverLiveModelsSync(apiKey, out err) ?? DiscoveredModels();
        }

        static List<string> BuildCandidateModels(string apiKey)
        {
            var candidates = new List<string>();
            string sel = ModelSelection;
            List<string> live = CachedOrFreshModels(apiKey);

            var filtered = new List<string>();
            foreach (string m in live)
            {
                if (m.IndexOf("transcribe", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (m.IndexOf("translate", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (m.IndexOf("robotics", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (!filtered.Contains(m)) filtered.Add(m);
            }
            if (filtered.Count == 0) filtered.AddRange(PreferredLiveOrder);

            string lastGood = (SetCfg.Get("addy-last-good-model") ?? "").Trim();
            if (lastGood.Length == 0) lastGood = (SetCfg.Get("addy-working-model") ?? "").Trim();
            if (sel == "auto" && (lastGood == "gemini-2.5-flash-native-audio-latest" || lastGood == "gemini-2.5-flash-native-audio-preview-12-2025" || lastGood == "gemini-3.1-flash-live-preview"))
                lastGood = "";

            if (sel != "auto")
            {
                if (!IsCoolingDown(sel)) candidates.Add(sel);
            }
            if (lastGood.Length > 0 && !IsCoolingDown(lastGood) && !candidates.Contains(lastGood))
                candidates.Add(lastGood);

            foreach (string pref in PreferredLiveOrder)
                if (filtered.Contains(pref) && !IsCoolingDown(pref) && !candidates.Contains(pref)) candidates.Add(pref);

            foreach (string m in filtered)
                if (!IsCoolingDown(m) && !candidates.Contains(m)) candidates.Add(m);

            if (candidates.Count == 0)
            {
                if (sel != "auto") candidates.Add(sel);
                foreach (string pref in PreferredLiveOrder) if (!candidates.Contains(pref)) candidates.Add(pref);
            }
            return candidates;
        }

        static void ConnectAndRun(string apiKey, bool openMic, CancellationToken token)
        {
            lastCloseDetail = "";
            List<string> candidates = BuildCandidateModels(apiKey);
            if (candidates.Count == 0) candidates.Add(DefaultModel);

            string lastReason = null;
            for (int ci = 0; ci < candidates.Count && !token.IsCancellationRequested && !intentionalStop; ci++)
            {
                string modelId = candidates[ci];
                bool retryCompat = false;
                for (int pass = 0; pass < 2 && !token.IsCancellationRequested && !intentionalStop; pass++)
                {
                    if (pass == 1 && !retryCompat) break;
                    bool compatibleSetup = (pass == 1);
                    string attemptErr;
                    bool shouldFallback, needsCompat;
                    activeConnectedModel = modelId;
                    Program.Log("AddyLive trying model '" + modelId + "'" + (compatibleSetup ? " (compat setup)" : ""));
                    SetState(AddyLiveState.Connecting, "Connecting (" + modelId + ")...");

                    bool completedNormally = RunSingleAttempt(apiKey, modelId, compatibleSetup, openMic, token, out attemptErr, out shouldFallback, out needsCompat);
                    if (completedNormally || token.IsCancellationRequested || intentionalStop) return;

                    lastReason = attemptErr;
                    lastCloseDetail = attemptErr ?? "";
                    if (IsQuotaError(attemptErr))
                    {
                        lock (quotaCooldowns) { quotaCooldowns[modelId] = DateTime.UtcNow.AddMinutes(30); }
                        Program.Log("AddyLive cooldown 30m for quota-limited model '" + modelId + "'");
                    }
                    retryCompat = (pass == 0 && needsCompat);
                    if (!retryCompat) resumptionHandle = "";
                    if (!retryCompat && !shouldFallback) break;
                }
            }

            if (!token.IsCancellationRequested && !intentionalStop)
            {
                activeConnectedModel = "";
                lastError = ShortError(lastReason);
                Program.Log("AddyLive all candidates failed: " + (lastReason ?? "unknown"));
                SetState(AddyLiveState.Error, lastError);
                CleanupConnectionOnly();
                AddyWake.SetPaused(false);
            }
        }

        static bool RunSingleAttempt(string apiKey, string modelId, bool compatibleSetup, bool openMic, CancellationToken token, out string closeReason, out bool shouldFallback, out bool needsCompat)
        {
            closeReason = null;
            shouldFallback = false;
            needsCompat = false;
            CancellationTokenSource attemptCts = null;
            System.Threading.Timer setupTimer = null;
            bool timedOutSetup = false;
            try
            {
                try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072 | (SecurityProtocolType)12288; }
                catch { try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { } }

                CleanupSocketsAndAudioOnly();
                if (token.IsCancellationRequested || intentionalStop) return true;

                var socket = new ClientWebSocket();
                socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
                attemptCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                CancellationToken attemptToken = attemptCts.Token;
                lock (gate)
                {
                    if (token.IsCancellationRequested || intentionalStop) { socket.Dispose(); return true; }
                    ws = socket;
                }

                LastStage = "[1] Connecting (" + modelId + ")";
                Program.Log("AddyLive [1] Connecting wss://generativelanguage.googleapis.com/ws/... (model=" + modelId + ")");
                Uri uri = new Uri(WsEndpoint + Uri.EscapeDataString(apiKey));
                using (var connectTimeout = new CancellationTokenSource(10000))
                using (var connectLinked = CancellationTokenSource.CreateLinkedTokenSource(attemptToken, connectTimeout.Token))
                {
                    socket.ConnectAsync(uri, connectLinked.Token).ConfigureAwait(false).GetAwaiter().GetResult();
                }
                if (attemptToken.IsCancellationRequested || intentionalStop) return true;

                // Prepare audio output first so incoming audio plays immediately after setupComplete.
                var spk = new WaveOutStream(24000, rms =>
                {
                    speakerLevel = rms;
                    PushWaveform(CurrentLevel);
                    if (rms > 0.015f) lastSpeakerAudio = DateTime.UtcNow;
                    Action<float> lv = LevelUpdated;
                    if (lv != null) lv(CurrentLevel);
                }, () =>
                {
                    if (IsActive && state == AddyLiveState.Speaking && interactionStatus == "IDLE")
                        SetState(AddyLiveState.Listening, StateLabel());
                });
                lock (gate)
                {
                    if (attemptToken.IsCancellationRequested || intentionalStop) { spk.Dispose(); return true; }
                    speaker = spk;
                }

                // Send Live API setup message.
                LastStage = "[2] Sending setup (" + modelId + ")";
                Program.Log("AddyLive [2] WebSocket Open \u2014 sending setup");
                var genCfg = new Dictionary<string, object>
                {
                    { "responseModalities", new[] { "AUDIO" } },
                    { "speechConfig", new Dictionary<string, object>
                        {
                            { "voiceConfig", new Dictionary<string, object>
                                {
                                    { "prebuiltVoiceConfig", new Dictionary<string, object> { { "voiceName", VoiceName } } }
                                }
                            }
                        }
                    }
                };
                bool isGemini25 = modelId.IndexOf("2.5", StringComparison.OrdinalIgnoreCase) >= 0;
                bool isGemini4 = modelId.IndexOf("gemini-4", StringComparison.OrdinalIgnoreCase) >= 0 && modelId.IndexOf("thinking", StringComparison.OrdinalIgnoreCase) < 0;
                if (!compatibleSetup)
                {
                    if (isGemini25)
                    {
                        int budget = (ExtendedThinking || modelId.IndexOf("thinking", StringComparison.OrdinalIgnoreCase) >= 0) ? 1024 : 0;
                        genCfg["thinkingConfig"] = new Dictionary<string, object> { { "thinkingBudget", budget } };
                    }
                    else if (ExtendedThinking || modelId.IndexOf("thinking", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        genCfg["thinkingConfig"] = new Dictionary<string, object> { { "thinkingLevel", "low" } };
                    }
                    else if (isGemini4)
                    {
                        genCfg["thinkingConfig"] = new Dictionary<string, object> { { "thinkingLevel", "MINIMAL" } };
                    }
                }

                var setup = new Dictionary<string, object>
                {
                    { "model", "models/" + modelId },
                    { "generationConfig", genCfg },
                    { "systemInstruction", new Dictionary<string, object>
                        {
                            { "parts", new object[] { new Dictionary<string, object> { { "text", AddyMemory.BuildSystemInstruction() } } } }
                        }
                    },
                    { "tools", AddyTools.Declarations(compatibleSetup) },
                    { "inputAudioTranscription", new Dictionary<string, object>() },
                    { "outputAudioTranscription", new Dictionary<string, object>() }
                };
                if (!compatibleSetup)
                {
                    setup["contextWindowCompression"] = new Dictionary<string, object> { { "slidingWindow", new Dictionary<string, object>() } };
                    setup["sessionResumption"] = !string.IsNullOrEmpty(resumptionHandle)
                        ? (object)new Dictionary<string, object> { { "handle", resumptionHandle } }
                        : new Dictionary<string, object>();
                    setup["realtimeInputConfig"] = new Dictionary<string, object>
                    {
                        { "automaticActivityDetection", new Dictionary<string, object>
                            {
                                { "disabled", false },
                                { "endOfSpeechSensitivity", "END_SENSITIVITY_HIGH" },
                                { "silenceDurationMs", 300 }
                            }
                        }
                    };
                }

                SendJson(new Dictionary<string, object> { { "setup", setup } });

                // Enforce a 10-second handshake timeout waiting for setupComplete.
                setupTimer = new System.Threading.Timer(_ =>
                {
                    if (!setupDone && !token.IsCancellationRequested && !intentionalStop)
                    {
                        timedOutSetup = true;
                        Program.Log("AddyLive timeout after 10s waiting for setupComplete at stage: " + LastStage + " (model=" + modelId + ")");
                        try { attemptCts.Cancel(); } catch { }
                        try { socket.Abort(); } catch { }
                    }
                }, null, 10000, Timeout.Infinite);

                // Start idle watchdog.
                lock (gate)
                {
                    if (!attemptToken.IsCancellationRequested)
                    {
                        idleTimer = new System.Threading.Timer(_ =>
                        {
                            if (!IsActive) return;
                            int mins = AddyTalk.IdleMinutes;
                            if ((DateTime.UtcNow - lastActivity).TotalMinutes >= mins && (speaker == null || !speaker.IsPlaying))
                            {
                                Program.Log("AddyLive idle timeout (" + mins + "m)");
                                StopSession(true);
                            }
                        }, null, 15000, 15000);
                    }
                }

                bool preSetupClose = false;
                ReceiveLoop(socket, modelId, openMic, attemptToken, setupTimer, out closeReason, out preSetupClose);
                if (token.IsCancellationRequested || intentionalStop) return true;

                if (timedOutSetup)
                {
                    closeReason = "Timed out after 10s waiting for setupComplete at " + LastStage;
                    needsCompat = false;
                    shouldFallback = true;
                    return false;
                }

                if (preSetupClose)
                {
                    string low = (closeReason ?? "").ToLowerInvariant();
                    needsCompat = !compatibleSetup && (low.Contains("invalidargument") || low.Contains("invalid argument") || low.Contains("invalidpayloaddata") || low.Contains("not supported") || low.Contains("1007") || low.Contains("unknown field") || low.Contains("behavior") || low.Contains("google_search") || low.Contains("googlesearch") || low.Contains("thinking") || low.Contains("realtimeinputconfig") || low.Contains("automaticactivitydetection"));
                    shouldFallback = !needsCompat;
                    return false;
                }

                bool canResume = setupDone && !string.IsNullOrEmpty(resumptionHandle) && reconnectAttempts < 3;
                if (canResume)
                {
                    TriggerReconnect(apiKey, lastOpenMic);
                    return true;
                }

                StopSession(true);
                return true;
            }
            catch (OperationCanceledException)
            {
                if (timedOutSetup && !token.IsCancellationRequested && !intentionalStop)
                {
                    closeReason = "Timed out after 10s waiting for setupComplete at " + LastStage;
                    shouldFallback = true;
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested || intentionalStop) return true;
                string msg = ex.InnerException != null ? ex.InnerException.Message : ex.Message;
                if (timedOutSetup) msg = "Timed out after 10s waiting for setupComplete at " + LastStage;
                Program.Log("AddyLive exception (" + modelId + " at " + LastStage + "): " + msg);
                closeReason = msg;
                if (!setupDone)
                {
                    shouldFallback = msg.IndexOf("401") < 0 && msg.IndexOf("403") < 0;
                    return false;
                }
                bool canResume = setupDone && !string.IsNullOrEmpty(resumptionHandle) && reconnectAttempts < 3 && msg.IndexOf("401") < 0 && msg.IndexOf("403") < 0;
                if (canResume)
                {
                    TriggerReconnect(apiKey, lastOpenMic);
                    return true;
                }
                lastError = ShortError(msg);
                SetState(AddyLiveState.Error, lastError);
                CleanupSocketsAndAudioOnly();
                AddyWake.SetPaused(false);
                return true;
            }
            finally
            {
                if (setupTimer != null) try { setupTimer.Dispose(); } catch { }
                if (attemptCts != null) try { attemptCts.Dispose(); } catch { }
            }
        }

        static void CleanupSocketsAndAudioOnly()
        {
            ClientWebSocket oldWs;
            WaveInStream oldMic;
            WaveOutStream oldSpeaker;
            System.Threading.Timer oldTimer;
            lock (gate)
            {
                oldWs = ws; ws = null;
                oldMic = mic; mic = null;
                oldSpeaker = speaker; speaker = null;
                oldTimer = idleTimer; idleTimer = null;
                setupDone = false;
            }
            if (oldTimer != null) try { oldTimer.Dispose(); } catch { }
            if (oldMic != null) try { oldMic.Dispose(); } catch { }
            if (oldSpeaker != null) try { oldSpeaker.Dispose(); } catch { }
            if (oldWs != null) { try { oldWs.Abort(); } catch { } try { oldWs.Dispose(); } catch { } }
        }

        static void TriggerReconnect(string apiKey, bool openMic)
        {
            int attempt = Interlocked.Increment(ref reconnectAttempts);
            if (attempt > 3 || intentionalStop) { StopSession(true); return; }
            int delayMs = attempt == 1 ? 500 : attempt == 2 ? 1500 : 3500;
            Program.Log("AddyLive reconnecting (attempt " + attempt + ", delay " + delayMs + "ms)");
            SetState(AddyLiveState.Connecting, "Reconnecting...");
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Thread.Sleep(delayMs);
                if (intentionalStop) return;
                CleanupSocketsAndAudioOnly();
                lock (gate)
                {
                    if (intentionalStop) return;
                    if (cts != null) { try { cts.Cancel(); cts.Dispose(); } catch { } }
                    cts = new CancellationTokenSource();
                    setupDone = false;
                    goAwayReconnect = false;
                    CancellationToken nextToken = cts.Token;
                    new Thread(() => ConnectAndRun(apiKey, openMic, nextToken)) { IsBackground = true, Name = "AddyLiveReconnect" }.Start();
                }
            });
        }

        static void CleanupConnectionOnly()
        {
            CancellationTokenSource oldCts;
            lock (gate)
            {
                oldCts = cts; cts = null;
            }
            CleanupSocketsAndAudioOnly();
            if (oldCts != null) { try { oldCts.Cancel(); } catch { } try { oldCts.Dispose(); } catch { } }
        }

        static void StartMic(CancellationToken token)
        {
            try
            {
                AddyWake.SetPaused(true);
                var w = new WaveInStream(16000, (pcm, rms) =>
                {
                    micLevel = rms;
                    PushWaveform(CurrentLevel);
                    Action<float> lv = LevelUpdated;
                    if (lv != null) lv(CurrentLevel);
                    if (!setupDone || token.IsCancellationRequested || micMuted) return;
                    if (PushToTalk && !pttHeld) return;
                    // Echo Guard: gate mic while speaker is actively outputting + snappy 140ms tail unless Headset mode is on.
                    if (EchoGuardActive && ((speaker != null && speaker.IsPlaying) || (DateTime.UtcNow - lastSpeakerAudio).TotalMilliseconds < 140))
                        return;
                    if (rms > 0.02f) lastActivity = DateTime.UtcNow;
                    if (rms > 0.045f) MarkSpeechChunkActive();
                    SendJson(new Dictionary<string, object>
                    {
                        { "realtimeInput", new Dictionary<string, object>
                            {
                                { "audio", new Dictionary<string, object>
                                    {
                                        { "mimeType", "audio/pcm;rate=16000" },
                                        { "data", Convert.ToBase64String(pcm) }
                                    }
                                }
                            }
                        }
                    });
                });
                lock (gate)
                {
                    if (token.IsCancellationRequested) { w.Dispose(); return; }
                    mic = w;
                }
                LastStage = "[5] Mic streaming";
                Program.Log("AddyLive [5] Mic started (16kHz PCM, device=" + WaveInStream.DefaultDeviceName() + ")");
            }
            catch (Exception ex)
            {
                Program.Log("AddyLive mic: " + ex.Message);
                lastError = "Microphone unavailable: " + ex.Message;
                SetState(AddyLiveState.Error, lastError);
            }
        }

        static void ReceiveLoop(ClientWebSocket socket, string modelId, bool openMic, CancellationToken token, System.Threading.Timer setupTimer, out string closeReason, out bool preSetupClose)
        {
            closeReason = null;
            preSetupClose = false;
            var buf = new byte[65536];
            var json = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
            int frameLogCount = 0;
            using (var ms = new MemoryStream())
            {
                while (!token.IsCancellationRequested && socket.State == WebSocketState.Open)
                {
                    ms.SetLength(0);
                    WebSocketReceiveResult res;
                    WebSocketMessageType msgType = WebSocketMessageType.Text;
                    do
                    {
                        res = socket.ReceiveAsync(new ArraySegment<byte>(buf), token).ConfigureAwait(false).GetAwaiter().GetResult();
                        msgType = res.MessageType;
                        if (msgType == WebSocketMessageType.Close)
                        {
                            string desc = res.CloseStatusDescription ?? "";
                            string statusStr = res.CloseStatus.HasValue ? res.CloseStatus.Value.ToString() : "Closed";
                            closeReason = string.IsNullOrWhiteSpace(desc) ? statusStr : (statusStr + ": " + desc);
                            Program.Log("AddyLive WebSocket close (" + modelId + ", setupDone=" + setupDone + "): " + closeReason);
                            preSetupClose = !setupDone;
                            return;
                        }
                        if (res.Count > 0 && (msgType == WebSocketMessageType.Binary || msgType == WebSocketMessageType.Text))
                        {
                            ms.Write(buf, 0, res.Count);
                        }
                    } while (!res.EndOfMessage);

                    if (ms.Length == 0) continue;
                    if (frameLogCount < 4)
                    {
                        frameLogCount++;
                        LastStage = "[3] Recv frame (" + msgType + ", " + ms.Length + "B)";
                        Program.Log("AddyLive [3] Recv frame (type=" + msgType + ", len=" + ms.Length + ")");
                    }
                    string raw = Encoding.UTF8.GetString(ms.ToArray());
                    var root = json.DeserializeObject(raw) as Dictionary<string, object>;
                    if (root != null)
                    {
                        object errObj;
                        if (root.TryGetValue("error", out errObj))
                        {
                            var ed = errObj as Dictionary<string, object>;
                            string errTxt = ed != null && ed.ContainsKey("message") ? Convert.ToString(ed["message"]) : raw;
                            Program.Log("AddyLive server error (" + modelId + "): " + errTxt);
                            closeReason = errTxt;
                            preSetupClose = !setupDone;
                        }
                        HandleMessage(root, openMic, token, setupTimer);
                    }
                }
            }
        }

        static void HandleMessage(Dictionary<string, object> msg, bool openMic, CancellationToken token, System.Threading.Timer setupTimer)
        {
            object v;
            if (msg.ContainsKey("setupComplete"))
            {
                setupDone = true;
                reconnectAttempts = 0;
                lastActivity = DateTime.UtcNow;
                if (setupTimer != null) try { setupTimer.Change(Timeout.Infinite, Timeout.Infinite); } catch { }
                long readyMs = connectTimer != null ? connectTimer.ElapsedMilliseconds : 0;
                LastStage = "[4] setupComplete (" + activeConnectedModel + ", " + readyMs + "ms)";
                Program.Log("AddyLive [4] setupComplete received \u2014 starting mic & audio (" + readyMs + " ms)");
                if (!string.IsNullOrWhiteSpace(activeConnectedModel))
                {
                    try
                    {
                        SetCfg.Set("addy-working-model", activeConnectedModel, false);
                        SetCfg.Set("addy-last-good-model", activeConnectedModel, false);
                    }
                    catch { }
                    Program.Log("AddyLive ready in " + readyMs + " ms with model '" + activeConnectedModel + "'");
                }
                if (openMic)
                {
                    StartMic(token);
                }
                SetState(AddyLiveState.Listening, StateLabel());
                if (pendingWakeGreeting)
                {
                    pendingWakeGreeting = false;
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        try
                        {
                            if (!setupDone || token.IsCancellationRequested || intentionalStop) return;
                            string cue = AddyMemory.BuildWakeGreetingCue();
                            SendJson(new Dictionary<string, object>
                            {
                                { "clientContent", new Dictionary<string, object>
                                    {
                                        { "turns", new object[]
                                            {
                                                new Dictionary<string, object>
                                                {
                                                    { "role", "user" },
                                                    { "parts", new object[] { new Dictionary<string, object> { { "text", cue } } } }
                                                }
                                            }
                                        },
                                        { "turnComplete", true }
                                    }
                                }
                            });
                        }
                        catch { }
                    });
                }
                return;
            }

            if (msg.TryGetValue("sessionResumptionUpdate", out v))
            {
                var sr = v as Dictionary<string, object>;
                object h;
                if (sr != null && sr.TryGetValue("newHandle", out h) && h is string)
                    resumptionHandle = (string)h;
            }

            if (msg.ContainsKey("goAway"))
            {
                Program.Log("AddyLive GoAway received — scheduling seamless resumption");
                goAwayReconnect = true;
                string key = SecretsStore.Get(SecretsStore.GeminiApiKey);
                if (!string.IsNullOrEmpty(key) && !intentionalStop && !string.IsNullOrEmpty(resumptionHandle))
                    TriggerReconnect(key, lastOpenMic);
            }

            if (msg.TryGetValue("interactionStatus", out v) && v is string)
            {
                interactionStatus = (string)v;
                if (interactionStatus == "IN_PROGRESS" && state != AddyLiveState.Speaking)
                    SetState(AddyLiveState.Thinking, "Thinking...");
                else if (interactionStatus == "IDLE" && (speaker == null || !speaker.IsPlaying))
                    SetState(AddyLiveState.Listening, StateLabel());
            }

            if (msg.TryGetValue("toolCall", out v))
            {
                RecordFirstResponseIfPending("toolCall");
                var tc = v as Dictionary<string, object>;
                Action<Dictionary<string, object>> handler = ToolCallReceived;
                if (tc != null && handler != null) handler(tc);
            }

            if (msg.TryGetValue("serverContent", out v))
            {
                var sc = v as Dictionary<string, object>;
                if (sc == null) return;
                lastActivity = DateTime.UtcNow;

                object interrupted;
                if (sc.TryGetValue("interrupted", out interrupted) && interrupted is bool && (bool)interrupted)
                {
                    if (speaker != null) speaker.Flush();
                    Action tcCb = TurnCompleted;
                    if (tcCb != null) tcCb();
                    SetState(AddyLiveState.Listening, StateLabel());
                }

                object inTrans;
                if (sc.TryGetValue("inputTranscription", out inTrans))
                {
                    var it = inTrans as Dictionary<string, object>;
                    object txt;
                    if (it != null && it.TryGetValue("text", out txt) && txt is string && ((string)txt).Length > 0)
                    {
                        string t = (string)txt;
                        Action<string> cb = UserTranscript;
                        if (cb != null) cb(t);
                        if (IsGoodbye(t))
                        {
                            RequestDismiss(450);
                            return;
                        }
                    }
                }

                object outTrans;
                if (sc.TryGetValue("outputTranscription", out outTrans))
                {
                    var ot = outTrans as Dictionary<string, object>;
                    object txt;
                    if (ot != null && ot.TryGetValue("text", out txt) && txt is string && ((string)txt).Length > 0)
                    {
                        RecordFirstResponseIfPending("transcript");
                        Action<string> cb = ModelTranscript;
                        if (cb != null) cb((string)txt);
                    }
                }

                object modelTurn;
                if (sc.TryGetValue("modelTurn", out modelTurn))
                {
                    var mt = modelTurn as Dictionary<string, object>;
                    object partsObj;
                    if (mt != null && mt.TryGetValue("parts", out partsObj))
                    {
                        var parts = partsObj as object[];
                        if (parts != null)
                        {
                            foreach (object pObj in parts)
                            {
                                var p = pObj as Dictionary<string, object>;
                                if (p == null) continue;
                                object inlineObj;
                                if (p.TryGetValue("inlineData", out inlineObj))
                                {
                                    var inline = inlineObj as Dictionary<string, object>;
                                    object b64;
                                    if (inline != null && inline.TryGetValue("data", out b64) && b64 is string)
                                    {
                                        byte[] pcm = Convert.FromBase64String((string)b64);
                                        if (pcm.Length > 0 && speaker != null)
                                        {
                                            RecordFirstResponseIfPending("audio");
                                            SetState(AddyLiveState.Speaking, "Speaking");
                                            speaker.Enqueue(pcm);
                                        }
                                    }
                                }
                            }
                        }
                    }
                }

                object tcFlag;
                if (sc.TryGetValue("turnComplete", out tcFlag) && tcFlag is bool && (bool)tcFlag)
                {
                    Action tcCb = TurnCompleted;
                    if (tcCb != null) tcCb();
                    if (interactionStatus == "IDLE" && (speaker == null || !speaker.IsPlaying))
                        SetState(AddyLiveState.Listening, StateLabel());
                }
            }
        }

        static bool IsGoodbye(string text)
        {
            string s = (text ?? "").Trim().ToLowerInvariant();
            string name = Regex.Escape(AddyMemory.AssistantName.ToLowerInvariant());
            return Regex.IsMatch(s, @"\b(bye|goodbye|see you|thank you|thanks|stop listening|go to sleep|close|that's all)\s+" + name + @"\b|^(close|bye|goodbye|stop|stop listening|go to sleep|that's all|thank you)[.! ]*$");
        }

        static void SendJson(Dictionary<string, object> payload)
        {
            ClientWebSocket socket;
            CancellationTokenSource tokenSrc;
            lock (gate) { socket = ws; tokenSrc = cts; }
            if (socket == null || tokenSrc == null || socket.State != WebSocketState.Open || tokenSrc.IsCancellationRequested) return;
            try
            {
                string json = new JavaScriptSerializer().Serialize(payload);
                byte[] bytes = Encoding.UTF8.GetBytes(json);
                lock (sendGate)
                {
                    if (socket.State != WebSocketState.Open || tokenSrc.IsCancellationRequested) return;
                    socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, tokenSrc.Token).ConfigureAwait(false).GetAwaiter().GetResult();
                }
            }
            catch (Exception ex)
            {
                if (!tokenSrc.IsCancellationRequested) Program.Log("AddyLive send: " + ex.Message);
            }
        }

        static void SetState(AddyLiveState next, string label)
        {
            state = next;
            Action<AddyLiveState, string> cb = StateChanged;
            if (cb != null) cb(next, label);
        }

        static string ShortError(string msg)
        {
            if (string.IsNullOrEmpty(msg)) return "Could not connect to Gemini Live.";
            if (msg.IndexOf("prepayment", StringComparison.OrdinalIgnoreCase) >= 0 || msg.IndexOf("credits are depleted", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Gemini API credits depleted. Check AI Studio billing.";
            if (msg.IndexOf("401", StringComparison.OrdinalIgnoreCase) >= 0 || msg.IndexOf("403", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Invalid Gemini API key. Check Settings > Addy.";
            if (msg.Length > 96) return msg.Substring(0, 96) + "...";
            return msg;
        }

        // ---------- WinMM PCM Audio Streams (16-bit mono, zero external dependencies) ----------

        [StructLayout(LayoutKind.Sequential, Pack = 2)]
        struct WAVEFORMATEX
        {
            public ushort wFormatTag, nChannels;
            public uint nSamplesPerSec, nAvgBytesPerSec;
            public ushort nBlockAlign, wBitsPerSample, cbSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct WAVEHDR
        {
            public IntPtr lpData;
            public uint dwBufferLength, dwBytesRecorded;
            public IntPtr dwUser;
            public uint dwFlags, dwLoops;
            public IntPtr lpNext, reserved;
        }

        const uint CALLBACK_EVENT = 0x00050000;
        const uint WHDR_DONE = 0x00000001;

        [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr h, int dev, ref WAVEFORMATEX fmt, IntPtr cb, IntPtr inst, uint flags);
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern int waveInGetDevCaps(IntPtr dev, out WAVEINCAPS caps, int size);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WAVEINCAPS
        {
            public ushort wMid, wPid;
            public uint vDriverVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname;
            public uint dwFormats;
            public ushort wChannels, wReserved1;
        }
        [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveInStart(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveInStop(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveInReset(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveInClose(IntPtr h);

        [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr h, int dev, ref WAVEFORMATEX fmt, IntPtr cb, IntPtr inst, uint flags);
        [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr h);

        static float ComputeRms(byte[] pcm, int len)
        {
            if (len < 2) return 0f;
            int samples = len / 2;
            double sum = 0;
            for (int i = 0; i < samples; i++)
            {
                short s = (short)(pcm[i * 2] | (pcm[i * 2 + 1] << 8));
                double norm = s / 32768.0;
                sum += norm * norm;
            }
            return (float)Math.Min(1.0, Math.Sqrt(sum / samples) * 3.5);
        }

        sealed class WaveInStream : IDisposable
        {
            public static string DefaultDeviceName()
            {
                try
                {
                    WAVEINCAPS caps;
                    if (waveInGetDevCaps(IntPtr.Zero, out caps, Marshal.SizeOf(typeof(WAVEINCAPS))) == 0 && !string.IsNullOrWhiteSpace(caps.szPname))
                        return caps.szPname.Trim();
                }
                catch { }
                return "Default Windows Microphone";
            }
            const int Buffers = 4;
            readonly IntPtr handle;
            readonly AutoResetEvent evt = new AutoResetEvent(false);
            readonly ManualResetEvent stopEvt = new ManualResetEvent(false);
            readonly IntPtr[] hdrPtrs = new IntPtr[Buffers];
            readonly byte[][] bufs = new byte[Buffers][];
            readonly GCHandle[] pins = new GCHandle[Buffers];
            readonly Action<byte[], float> onData;
            readonly Thread worker;
            volatile bool disposed;

            public WaveInStream(int sampleRate, Action<byte[], float> onData)
            {
                this.onData = onData;
                var fmt = new WAVEFORMATEX
                {
                    wFormatTag = 1, nChannels = 1, nSamplesPerSec = (uint)sampleRate,
                    wBitsPerSample = 16, nBlockAlign = 2, nAvgBytesPerSec = (uint)(sampleRate * 2), cbSize = 0
                };
                int err = waveInOpen(out handle, -1, ref fmt, evt.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CALLBACK_EVENT);
                if (err != 0) throw new InvalidOperationException("waveInOpen failed (" + err + ")");

                int chunkBytes = sampleRate / 25 * 2; // 40 ms chunks = 1280 bytes at 16kHz
                int hdrSize = Marshal.SizeOf(typeof(WAVEHDR));
                for (int i = 0; i < Buffers; i++)
                {
                    bufs[i] = new byte[chunkBytes];
                    pins[i] = GCHandle.Alloc(bufs[i], GCHandleType.Pinned);
                    var h = new WAVEHDR { lpData = pins[i].AddrOfPinnedObject(), dwBufferLength = (uint)chunkBytes };
                    hdrPtrs[i] = Marshal.AllocHGlobal(hdrSize);
                    Marshal.StructureToPtr(h, hdrPtrs[i], false);
                    waveInPrepareHeader(handle, hdrPtrs[i], hdrSize);
                    waveInAddBuffer(handle, hdrPtrs[i], hdrSize);
                }
                waveInStart(handle);
                worker = new Thread(Loop) { IsBackground = true, Name = "AddyMicIn" };
                worker.Start();
            }

            void Loop()
            {
                int hdrSize = Marshal.SizeOf(typeof(WAVEHDR));
                WaitHandle[] handles = { evt, stopEvt };
                while (!disposed)
                {
                    int idx = WaitHandle.WaitAny(handles, 100);
                    if (idx == 1 || disposed) break;
                    for (int i = 0; i < Buffers && !disposed; i++)
                    {
                        var h = (WAVEHDR)Marshal.PtrToStructure(hdrPtrs[i], typeof(WAVEHDR));
                        if ((h.dwFlags & WHDR_DONE) == 0) continue;
                        if (h.dwBytesRecorded > 0)
                        {
                            var copy = new byte[h.dwBytesRecorded];
                            Buffer.BlockCopy(bufs[i], 0, copy, 0, copy.Length);
                            try { onData(copy, ComputeRms(copy, copy.Length)); } catch { }
                        }
                        if (!disposed) waveInAddBuffer(handle, hdrPtrs[i], hdrSize);
                    }
                }
            }

            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                stopEvt.Set();
                try { waveInStop(handle); waveInReset(handle); } catch { }
                try { if (worker != null && worker.IsAlive) worker.Join(400); } catch { }
                int hdrSize = Marshal.SizeOf(typeof(WAVEHDR));
                for (int i = 0; i < Buffers; i++)
                {
                    if (hdrPtrs[i] != IntPtr.Zero)
                    {
                        try { waveInUnprepareHeader(handle, hdrPtrs[i], hdrSize); } catch { }
                        Marshal.FreeHGlobal(hdrPtrs[i]);
                        hdrPtrs[i] = IntPtr.Zero;
                    }
                    if (pins[i].IsAllocated) pins[i].Free();
                }
                try { waveInClose(handle); } catch { }
                evt.Dispose();
                stopEvt.Dispose();
            }
        }

        sealed class WaveOutStream : IDisposable
        {
            const int Slots = 12;
            readonly IntPtr handle;
            readonly AutoResetEvent evt = new AutoResetEvent(false);
            readonly AutoResetEvent dataEvt = new AutoResetEvent(false);
            readonly ManualResetEvent stopEvt = new ManualResetEvent(false);
            readonly Queue<byte[]> pending = new Queue<byte[]>();
            readonly object qGate = new object();
            readonly IntPtr[] hdrPtrs = new IntPtr[Slots];
            readonly GCHandle[] dataPins = new GCHandle[Slots];
            readonly bool[] inFlight = new bool[Slots];
            readonly Action<float> onRms;
            readonly Action onDrained;
            readonly Thread worker;
            volatile bool disposed;
            volatile int activeCount;

            public bool IsPlaying
            {
                get
                {
                    lock (qGate) return activeCount > 0 || pending.Count > 0;
                }
            }

            public WaveOutStream(int sampleRate, Action<float> onRms, Action onDrained)
            {
                this.onRms = onRms;
                this.onDrained = onDrained;
                var fmt = new WAVEFORMATEX
                {
                    wFormatTag = 1, nChannels = 1, nSamplesPerSec = (uint)sampleRate,
                    wBitsPerSample = 16, nBlockAlign = 2, nAvgBytesPerSec = (uint)(sampleRate * 2), cbSize = 0
                };
                int err = waveOutOpen(out handle, -1, ref fmt, evt.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CALLBACK_EVENT);
                if (err != 0) throw new InvalidOperationException("waveOutOpen failed (" + err + ")");
                int hdrSize = Marshal.SizeOf(typeof(WAVEHDR));
                for (int i = 0; i < Slots; i++) hdrPtrs[i] = Marshal.AllocHGlobal(hdrSize);
                worker = new Thread(Loop) { IsBackground = true, Name = "AddySpeakerOut" };
                worker.Start();
            }

            public void Enqueue(byte[] pcm)
            {
                if (disposed || pcm == null || pcm.Length == 0) return;
                lock (qGate) pending.Enqueue(pcm);
                dataEvt.Set();
            }

            public void Flush()
            {
                lock (qGate) pending.Clear();
                try { waveOutReset(handle); } catch { }
                try { onRms(0f); } catch { }
            }

            void Loop()
            {
                int hdrSize = Marshal.SizeOf(typeof(WAVEHDR));
                WaitHandle[] handles = { evt, dataEvt, stopEvt };
                while (!disposed)
                {
                    WaitHandle.WaitAny(handles, 80);
                    if (disposed) break;

                    // Reclaim completed slots.
                    for (int i = 0; i < Slots; i++)
                    {
                        if (!inFlight[i]) continue;
                        var h = (WAVEHDR)Marshal.PtrToStructure(hdrPtrs[i], typeof(WAVEHDR));
                        if ((h.dwFlags & WHDR_DONE) == 0) continue;
                        waveOutUnprepareHeader(handle, hdrPtrs[i], hdrSize);
                        if (dataPins[i].IsAllocated) dataPins[i].Free();
                        inFlight[i] = false;
                        lock (qGate) activeCount = Math.Max(0, activeCount - 1);
                    }

                    // Submit queued PCM chunks into free slots.
                    for (int i = 0; i < Slots && !disposed; i++)
                    {
                        if (inFlight[i]) continue;
                        byte[] chunk = null;
                        lock (qGate) { if (pending.Count > 0) chunk = pending.Dequeue(); }
                        if (chunk == null) break;
                        dataPins[i] = GCHandle.Alloc(chunk, GCHandleType.Pinned);
                        var h = new WAVEHDR { lpData = dataPins[i].AddrOfPinnedObject(), dwBufferLength = (uint)chunk.Length };
                        Marshal.StructureToPtr(h, hdrPtrs[i], false);
                        if (waveOutPrepareHeader(handle, hdrPtrs[i], hdrSize) == 0 && waveOutWrite(handle, hdrPtrs[i], hdrSize) == 0)
                        {
                            inFlight[i] = true;
                            lock (qGate) activeCount++;
                            try { onRms(ComputeRms(chunk, chunk.Length)); } catch { }
                        }
                        else
                        {
                            try { waveOutUnprepareHeader(handle, hdrPtrs[i], hdrSize); } catch { }
                            if (dataPins[i].IsAllocated) dataPins[i].Free();
                        }
                    }

                    bool empty;
                    lock (qGate) empty = activeCount == 0 && pending.Count == 0;
                    if (empty)
                    {
                        try { onRms(0f); } catch { }
                        try { if (onDrained != null) onDrained(); } catch { }
                    }
                }
            }

            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                stopEvt.Set();
                try { waveOutReset(handle); } catch { }
                try { if (worker != null && worker.IsAlive) worker.Join(400); } catch { }
                int hdrSize = Marshal.SizeOf(typeof(WAVEHDR));
                for (int i = 0; i < Slots; i++)
                {
                    if (inFlight[i]) try { waveOutUnprepareHeader(handle, hdrPtrs[i], hdrSize); } catch { }
                    if (dataPins[i].IsAllocated) dataPins[i].Free();
                    if (hdrPtrs[i] != IntPtr.Zero) { Marshal.FreeHGlobal(hdrPtrs[i]); hdrPtrs[i] = IntPtr.Zero; }
                }
                try { waveOutClose(handle); } catch { }
                evt.Dispose();
                dataEvt.Dispose();
                stopEvt.Dispose();
            }
        }
    }
}
