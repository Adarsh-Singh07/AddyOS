// Zero-cost local "Hey Addy" wake-word listener using Windows System.Speech.Recognition.
// Locked strictly to the closed "Hey Addy" grammar; Gemini Live stays disconnected while idle.

using System;
using System.IO;
using System.Media;
using System.Speech.Recognition;
using System.Threading;

namespace AddyOS
{
    static class AddyWake
    {
        static readonly object gate = new object();
        static SpeechRecognitionEngine engine;
        static Action onWake;
        static volatile bool paused;
        static volatile bool running;
        static volatile string statusText = "Off";
        static volatile string activePhrase = "";
        static DateTime lastWake = DateTime.MinValue;

        public static bool Enabled
        {
            get { return SetCfg.GetBool("addy-wake", true); }
            set { SetCfg.SetBool("addy-wake", value); Refresh(); }
        }

        public static bool Muted
        {
            get { return SetCfg.GetBool("addy-wake-muted", false); }
            set { SetCfg.SetBool("addy-wake-muted", value); Refresh(); }
        }

        public static bool IsListening { get { return running && !paused && Enabled && !Muted; } }
        public static string StatusText { get { return statusText; } }
        public static string UiKey { get { return (Enabled ? "1" : "0") + (Muted ? "m" : "") + (IsListening ? "L" : ""); } }

        public static void Start(Action wakeCallback)
        {
            lock (gate) { onWake = wakeCallback; }
            Refresh();
        }

        public static void SetPaused(bool value)
        {
            paused = value;
            if (value) TeardownSync();
            Refresh();
        }

        public static void Stop()
        {
            lock (gate) { onWake = null; }
            Teardown();
        }

        public static void Refresh() { Refresh(false); }

        public static void Refresh(bool forceRestart)
        {
            string sig = AddyMemory.AssistantName + "|" + AddyMemory.WakeGreetingsRaw;
            var phrases = AddyMemory.WakePhrases();
            bool want = SetCfg.GetBool("island-addy", true) && Enabled && !Muted && !paused && onWake != null;
            if (!want)
            {
                statusText = !SetCfg.GetBool("island-addy", true) || !Enabled ? "Off" : Muted ? "Muted" : paused ? "Paused (" + AddyMemory.AssistantName + " active)" : "Off";
                Teardown();
                return;
            }
            if ((forceRestart || !string.Equals(activePhrase, sig, StringComparison.OrdinalIgnoreCase)) && (engine != null || running))
            {
                TeardownSync();
            }
            lock (gate)
            {
                if (engine != null || running) return;
                activePhrase = sig;
                running = true;
                statusText = "Starting...";
            }
            ThreadPool.QueueUserWorkItem(_ => StartWorker(phrases));
        }

        static void StartWorker(System.Collections.Generic.List<string> phrases)
        {
            try
            {
                if (!SetCfg.GetBool("island-addy", true) || !Enabled || Muted || paused || onWake == null || phrases == null || phrases.Count == 0)
                {
                    running = false;
                    return;
                }
                var choices = new Choices(phrases.ToArray());
                var e = new SpeechRecognitionEngine();
                e.SetInputToDefaultAudioDevice();
                var gb = new GrammarBuilder(choices) { Culture = e.RecognizerInfo.Culture };
                e.LoadGrammar(new Grammar(gb));
                e.SpeechRecognized += (s, a) =>
                {
                    if (a == null || a.Result == null || a.Result.Confidence < 0.55f) return;
                    if (paused || Muted || !Enabled) return;
                    if ((DateTime.UtcNow - lastWake).TotalMilliseconds < 1500) return;
                    lastWake = DateTime.UtcNow;
                    Program.Log("AddyWake heard '" + a.Result.Text + "' (conf=" + a.Result.Confidence.ToString("0.00") + ")");
                    paused = true;
                    Teardown();
                    PlayChime();
                    Action cb;
                    lock (gate) { cb = onWake; }
                    if (cb != null) cb();
                };
                e.RecognizeCompleted += (s, a) =>
                {
                    if (a != null && a.Error != null) Program.Log("AddyWake error: " + a.Error.Message);
                };

                lock (gate)
                {
                    if (!running || paused || Muted || !Enabled || onWake == null)
                    {
                        try { e.Dispose(); } catch { }
                        running = false;
                        return;
                    }
                    engine = e;
                    e.RecognizeAsync(RecognizeMode.Multiple);
                    string preview = string.Join(" / ", phrases.ToArray());
                    if (preview.Length > 48) preview = phrases[0] + " (+" + (phrases.Count - 1) + " more)";
                    statusText = "Listening (" + preview + ")";
                    Program.Log("AddyWake listening for: " + string.Join(", ", phrases.ToArray()));
                }
            }
            catch (Exception ex)
            {
                Program.Log("AddyWake unavailable: " + ex.Message);
                statusText = "Unavailable (check mic / speech pack)";
                running = false;
                Teardown();
            }
        }

        static void TeardownSync()
        {
            SpeechRecognitionEngine e;
            lock (gate)
            {
                e = engine;
                engine = null;
                running = false;
            }
            if (e != null)
            {
                try { e.RecognizeAsyncCancel(); } catch { }
                try { e.Dispose(); } catch { }
            }
        }

        static void Teardown()
        {
            SpeechRecognitionEngine e;
            lock (gate)
            {
                e = engine;
                engine = null;
                running = false;
            }
            if (e != null)
            {
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try { e.RecognizeAsyncCancel(); } catch { }
                    try { e.Dispose(); } catch { }
                });
            }
        }

        // Subtle two-tone glass chime generated in memory (16-bit PCM WAV).
        public static void PlayChime()
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    const int rate = 24000;
                    int samples = (int)(rate * 0.22);
                    byte[] wav = new byte[44 + samples * 2];
                    WriteHeader(wav, rate, samples * 2);
                    for (int i = 0; i < samples; i++)
                    {
                        double t = i / (double)rate;
                        double env1 = Math.Exp(-t * 18.0) * Math.Min(1.0, t / 0.008);
                        double t2 = Math.Max(0.0, t - 0.07);
                        double env2 = t >= 0.07 ? Math.Exp(-t2 * 16.0) * Math.Min(1.0, t2 / 0.008) : 0.0;
                        double v = 0.22 * (env1 * Math.Sin(2 * Math.PI * 587.33 * t) + env2 * Math.Sin(2 * Math.PI * 880.0 * t2));
                        short pcm = (short)Math.Max(-32767, Math.Min(32767, (int)(v * 32767)));
                        wav[44 + i * 2] = (byte)(pcm & 0xFF);
                        wav[44 + i * 2 + 1] = (byte)((pcm >> 8) & 0xFF);
                    }
                    using (var ms = new MemoryStream(wav))
                    using (var sp = new SoundPlayer(ms))
                        sp.PlaySync();
                }
                catch { }
            });
        }

        static void WriteHeader(byte[] b, int rate, int dataLen)
        {
            Action<int, string> str = (o, s) => { for (int i = 0; i < s.Length; i++) b[o + i] = (byte)s[i]; };
            Action<int, int> i32 = (o, v) => { b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); b[o + 2] = (byte)(v >> 16); b[o + 3] = (byte)(v >> 24); };
            Action<int, short> i16 = (o, v) => { b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); };
            str(0, "RIFF"); i32(4, 36 + dataLen); str(8, "WAVE"); str(12, "fmt ");
            i32(16, 16); i16(20, 1); i16(22, 1); i32(24, rate); i32(28, rate * 2); i16(32, 2); i16(34, 16);
            str(36, "data"); i32(40, dataLen);
        }
    }
}
