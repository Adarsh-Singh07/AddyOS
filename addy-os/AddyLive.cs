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
        public const string DefaultModel = "gemini-3.8-live";
        public const string ExtendedModel = "gemini-3.8-live-extended-thinking";
        public static readonly string[] Voices = { "Zephyr", "Aoede", "Puck", "Charon", "Kore", "Fenrir" };

        const string WsEndpoint = "wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent?key=";

        static readonly object gate = new object();
        static readonly object sendGate = new object();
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
        static string resumptionHandle = "";
        static string interactionStatus = "IDLE";
        static volatile bool intentionalStop;
        static volatile bool goAwayReconnect;
        static volatile bool lastOpenMic = true;
        static volatile int reconnectAttempts;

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

        // Validates a Gemini API key against the Gemini REST models endpoint asynchronously.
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
                try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create("https://generativelanguage.googleapis.com/v1beta/models?pageSize=1&key=" + Uri.EscapeDataString(key));
                    req.Method = "GET";
                    req.Timeout = 12000;
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        reader.ReadToEnd();
                        done(true, "Connected \u2014 Gemini API key verified (" + ModelName + " ready).");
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
                        done(false, detail);
                        return;
                    }
                    done(false, "Network error: " + ex.Message);
                }
                catch (Exception ex) { done(false, ex.Message); }
            });
        }
        public static bool MicMuted { get { return micMuted; } set { micMuted = value; } }
        public static string UiKey { get { return state + "|" + (micMuted ? "m" : "u") + "|" + (int)(CurrentLevel * 10); } }

        public static bool ExtendedThinking
        {
            get { return SetCfg.GetBool("addy-thinking", false); }
            set { SetCfg.SetBool("addy-thinking", value); }
        }
        public static string ModelName { get { return ExtendedThinking ? ExtendedModel : DefaultModel; } }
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
                SetState(AddyLiveState.Connecting, "Connecting to Gemini Live...");
                CancellationToken token = cts.Token;
                ThreadPool.QueueUserWorkItem(_ => ConnectAndRun(apiKey, openMic, token));
            }
            return true;
        }

        public static void StopSession(bool resumeWake = true)
        {
            intentionalStop = true;
            goAwayReconnect = false;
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
                // Wait briefly for setupComplete before sending text.
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    DateTime waitUntil = DateTime.UtcNow.AddSeconds(8);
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

        static void ConnectAndRun(string apiKey, bool openMic, CancellationToken token)
        {
            try
            {
                try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072 | (SecurityProtocolType)12288; }
                catch { try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { } }

                var socket = new ClientWebSocket();
                socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
                lock (gate)
                {
                    if (token.IsCancellationRequested) { socket.Dispose(); return; }
                    ws = socket;
                }

                Uri uri = new Uri(WsEndpoint + Uri.EscapeDataString(apiKey));
                socket.ConnectAsync(uri, token).GetAwaiter().GetResult();

                // Prepare audio output first so incoming audio plays immediately.
                var spk = new WaveOutStream(24000, rms =>
                {
                    speakerLevel = rms;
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
                    if (token.IsCancellationRequested) { spk.Dispose(); return; }
                    speaker = spk;
                }

                // Send Live API setup message.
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
                if (ExtendedThinking)
                {
                    genCfg["thinkingConfig"] = new Dictionary<string, object> { { "thinkingLevel", "low" } };
                }

                var setup = new Dictionary<string, object>
                {
                    { "model", "models/" + ModelName },
                    { "generationConfig", genCfg },
                    { "systemInstruction", new Dictionary<string, object>
                        {
                            { "parts", new object[] { new Dictionary<string, object> { { "text", AddyMemory.BuildSystemInstruction() } } } }
                        }
                    },
                    { "tools", AddyTools.Declarations() },
                    { "inputAudioTranscription", new Dictionary<string, object>() },
                    { "outputAudioTranscription", new Dictionary<string, object>() },
                    { "contextWindowCompression", new Dictionary<string, object> { { "slidingWindow", new Dictionary<string, object>() } } }
                };
                if (!string.IsNullOrEmpty(resumptionHandle))
                {
                    setup["sessionResumption"] = new Dictionary<string, object> { { "handle", resumptionHandle } };
                }
                else
                {
                    setup["sessionResumption"] = new Dictionary<string, object>();
                }

                SendJson(new Dictionary<string, object> { { "setup", setup } });

                // Start idle watchdog.
                lock (gate)
                {
                    if (!token.IsCancellationRequested)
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

                if (openMic)
                {
                    StartMic(token);
                }

                ReceiveLoop(socket, token);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested && !intentionalStop)
                {
                    string msg = ex.InnerException != null ? ex.InnerException.Message : ex.Message;
                    Program.Log("AddyLive error: " + msg);
                    bool canResume = setupDone && !string.IsNullOrEmpty(resumptionHandle) && reconnectAttempts < 3 && msg.IndexOf("401") < 0 && msg.IndexOf("403") < 0;
                    if (canResume)
                    {
                        TriggerReconnect(apiKey, lastOpenMic);
                        return;
                    }
                    lastError = ShortError(msg);
                    SetState(AddyLiveState.Error, lastError);
                    StopSession(true);
                }
            }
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
                CleanupConnectionOnly();
                lock (gate)
                {
                    if (intentionalStop) return;
                    cts = new CancellationTokenSource();
                    setupDone = false;
                    goAwayReconnect = false;
                    CancellationToken nextToken = cts.Token;
                    ThreadPool.QueueUserWorkItem(__ => ConnectAndRun(apiKey, openMic, nextToken));
                }
            });
        }

        static void CleanupConnectionOnly()
        {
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
            }
            if (oldTimer != null) try { oldTimer.Dispose(); } catch { }
            if (oldCts != null) try { oldCts.Cancel(); } catch { }
            if (oldMic != null) try { oldMic.Dispose(); } catch { }
            if (oldSpeaker != null) try { oldSpeaker.Dispose(); } catch { }
            if (oldWs != null) { try { oldWs.Dispose(); } catch { } }
            if (oldCts != null) try { oldCts.Dispose(); } catch { }
        }

        static void StartMic(CancellationToken token)
        {
            try
            {
                var w = new WaveInStream(16000, (pcm, rms) =>
                {
                    micLevel = rms;
                    Action<float> lv = LevelUpdated;
                    if (lv != null) lv(CurrentLevel);
                    if (!setupDone || token.IsCancellationRequested || micMuted) return;
                    if (PushToTalk && !pttHeld) return;
                    // Echo Guard: gate mic while speaker is actively outputting + 180ms tail unless Headset mode is on.
                    if (EchoGuardActive && ((speaker != null && speaker.IsPlaying) || (DateTime.UtcNow - lastSpeakerAudio).TotalMilliseconds < 180))
                        return;
                    if (rms > 0.02f) lastActivity = DateTime.UtcNow;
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
            }
            catch (Exception ex)
            {
                Program.Log("AddyLive mic: " + ex.Message);
                lastError = "Microphone unavailable: " + ex.Message;
                SetState(AddyLiveState.Error, lastError);
            }
        }

        static void ReceiveLoop(ClientWebSocket socket, CancellationToken token)
        {
            var buf = new byte[65536];
            var json = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
            using (var ms = new MemoryStream())
            {
                while (!token.IsCancellationRequested && socket.State == WebSocketState.Open)
                {
                    ms.SetLength(0);
                    WebSocketReceiveResult res;
                    do
                    {
                        res = socket.ReceiveAsync(new ArraySegment<byte>(buf), token).GetAwaiter().GetResult();
                        if (res.MessageType == WebSocketMessageType.Close)
                        {
                            if (!token.IsCancellationRequested) StopSession(true);
                            return;
                        }
                        if (res.Count > 0) ms.Write(buf, 0, res.Count);
                    } while (!res.EndOfMessage);

                    if (ms.Length == 0) continue;
                    string raw = Encoding.UTF8.GetString(ms.ToArray());
                    var root = json.DeserializeObject(raw) as Dictionary<string, object>;
                    if (root != null) HandleMessage(root);
                }
            }
        }

        static void HandleMessage(Dictionary<string, object> msg)
        {
            object v;
            if (msg.ContainsKey("setupComplete"))
            {
                setupDone = true;
                reconnectAttempts = 0;
                lastActivity = DateTime.UtcNow;
                SetState(AddyLiveState.Listening, StateLabel());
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
                            ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(400); StopSession(true); });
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
            return Regex.IsMatch(s, @"\b(bye|goodbye|see you|stop listening|that's all)\s+" + name + @"\b|\b(bye|goodbye)\b[.!]?$");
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
                    socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, tokenSrc.Token).GetAwaiter().GetResult();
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
                        activeCount = Math.Max(0, activeCount - 1);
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
                        waveOutPrepareHeader(handle, hdrPtrs[i], hdrSize);
                        waveOutWrite(handle, hdrPtrs[i], hdrSize);
                        inFlight[i] = true;
                        activeCount++;
                        try { onRms(ComputeRms(chunk, chunk.Length)); } catch { }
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
