// The streaming speech engine: sherpa-onnx (k2-fsa, Apache-2.0) with an Indian-English streaming Zipformer (Apache-2.0).
// Words come out while they are spoken, on the CPU, on this PC. The runtime and model are downloaded only from Settings >
// Dictation, into MacDock's data folder; the struct layout below is the C API of release v2.0.3.

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace MacDock
{
    sealed class SherpaDictation : IDisposable
    {
        internal static string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"MacDock\speech");
        public static string RuntimeDir { get { return Path.Combine(Root, "sherpa-2.0.3"); } }
        public static string ModelDir { get { return Path.Combine(Root, "zipformer-indian-en"); } }

        public const string Encoder = "encoder-epoch-10-avg-5-chunk-64-left-256.int8.onnx", Decoder = "decoder-epoch-10-avg-5-chunk-64-left-256.int8.onnx",
            Joiner = "joiner-epoch-10-avg-5-chunk-64-left-256.int8.onnx", Tokens = "tokens.txt";

        public static bool Installed
        {
            get
            {
                return File.Exists(Path.Combine(RuntimeDir, "sherpa-onnx-c-api.dll")) && File.Exists(Path.Combine(RuntimeDir, "onnxruntime.dll"))
                    && File.Exists(Path.Combine(ModelDir, Encoder)) && File.Exists(Path.Combine(ModelDir, Decoder)) && File.Exists(Path.Combine(ModelDir, Joiner)) && File.Exists(Path.Combine(ModelDir, Tokens));
            }
        }

        public static bool Selected { get { return Installed && SetCfg.Get("dictation-live") != "whisper"; } }

        [StructLayout(LayoutKind.Sequential)] struct Transducer { public string encoder, decoder, joiner; }
        [StructLayout(LayoutKind.Sequential)] struct Paraformer { public string encoder, decoder; }
        [StructLayout(LayoutKind.Sequential)]
        struct ModelConfig
        {
            public Transducer transducer; public Paraformer paraformer; public string zipformer2Ctc, tokens; public int threads; public string provider; public int debug;
            public string modelType, modelingUnit, bpeVocab; public IntPtr tokensBuf; public int tokensBufSize; public string nemoCtc, toneCtc;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Config
        {
            public int sampleRate, featureDim; public ModelConfig model; public string decodingMethod; public int maxActivePaths, endpoint;
            public float rule1, rule2, rule3; public string hotwordsFile; public float hotwordsScore; public string graph; public int maxActive;
            public string ruleFsts, ruleFars; public float blankPenalty; public IntPtr hotwordsBuf; public int hotwordsBufSize; public string dictDir, lexicon, hrFsts;
        }

        const string Dll = "sherpa-onnx-c-api.dll";
        const CallingConvention C = CallingConvention.Cdecl;
        [DllImport(Dll, CallingConvention = C)] static extern IntPtr SherpaOnnxCreateOnlineRecognizer(ref Config config);
        [DllImport(Dll, CallingConvention = C)] static extern void SherpaOnnxDestroyOnlineRecognizer(IntPtr recognizer);
        [DllImport(Dll, CallingConvention = C)] static extern IntPtr SherpaOnnxCreateOnlineStream(IntPtr recognizer);
        [DllImport(Dll, CallingConvention = C)] static extern void SherpaOnnxDestroyOnlineStream(IntPtr stream);
        [DllImport(Dll, CallingConvention = C)] static extern void SherpaOnnxOnlineStreamAcceptWaveform(IntPtr stream, int rate, float[] samples, int n);
        [DllImport(Dll, CallingConvention = C)] static extern int SherpaOnnxIsOnlineStreamReady(IntPtr recognizer, IntPtr stream);
        [DllImport(Dll, CallingConvention = C)] static extern void SherpaOnnxDecodeOnlineStream(IntPtr recognizer, IntPtr stream);
        [DllImport(Dll, CallingConvention = C)] static extern IntPtr SherpaOnnxGetOnlineStreamResult(IntPtr recognizer, IntPtr stream);
        [DllImport(Dll, CallingConvention = C)] static extern void SherpaOnnxDestroyOnlineRecognizerResult(IntPtr result);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);

        static readonly object gate = new object();
        static IntPtr recognizer; // unloaded after a few idle minutes
        static int streams;
        static System.Threading.Timer idle;
        static volatile bool loading;
        internal static int Threads = 1, IdleMs = 600000;

        public static bool Ready { get { return recognizer != IntPtr.Zero; } }

        // Loads on a threadpool thread, so neither the microphone nor the screen waits for it.
        public static void LoadSoon(Action<Exception> failed)
        {
            if (Ready || loading) return;
            loading = true;
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                try { Load(); }
                catch (Exception e) { Program.Log("Dictation streaming engine: " + e.Message); if (failed != null) failed(e); }
                finally { loading = false; }
            });
        }

        static void IdleSoon()
        {
            if (idle == null) idle = new System.Threading.Timer(_ => Unload());
            idle.Change(IdleMs, System.Threading.Timeout.Infinite);
        }

        public static void Unload()
        {
            lock (gate)
            {
                if (streams > 0 || recognizer == IntPtr.Zero) return;
                SherpaOnnxDestroyOnlineRecognizer(recognizer);
                recognizer = IntPtr.Zero;
            }
        }

        // Loads the runtime and model (once). Throws when they can't be used.
        public static void Load()
        {
            lock (gate)
            {
                if (recognizer != IntPtr.Zero) return;
                // Full paths, with the DLL's own folder searched first: Windows has an older onnxruntime.dll of its own.
                foreach (string dll in new[] { "onnxruntime.dll", Dll })
                    if (LoadLibraryEx(Path.Combine(RuntimeDir, dll), IntPtr.Zero, 8) == IntPtr.Zero) throw new InvalidOperationException(dll + " could not be loaded (" + Marshal.GetLastWin32Error() + ")");
                var c = new Config { sampleRate = 16000, featureDim = 80, decodingMethod = "greedy_search", maxActivePaths = 4 };
                c.model.transducer.encoder = Path.Combine(ModelDir, Encoder);
                c.model.transducer.decoder = Path.Combine(ModelDir, Decoder);
                c.model.transducer.joiner = Path.Combine(ModelDir, Joiner);
                c.model.tokens = Path.Combine(ModelDir, Tokens);
                c.model.threads = Threads;
                c.model.provider = "cpu";
                recognizer = SherpaOnnxCreateOnlineRecognizer(ref c);
                if (recognizer == IntPtr.Zero) throw new InvalidOperationException("the speech model could not be opened");
                IdleSoon();
            }
        }

        IntPtr stream;

        public SherpaDictation()
        {
            lock (gate) { Load(); stream = SherpaOnnxCreateOnlineStream(recognizer); streams++; }
        }

        // Feeds 16-bit mono 16 kHz audio and returns everything recognised in this phrase so far.
        public string Hear(byte[] pcm)
        {
            if (stream == IntPtr.Zero) return "";
            var samples = new float[pcm.Length / 2];
            for (int i = 0; i < samples.Length; i++) samples[i] = BitConverter.ToInt16(pcm, i * 2) / 32768f;
            SherpaOnnxOnlineStreamAcceptWaveform(stream, 16000, samples, samples.Length);
            while (SherpaOnnxIsOnlineStreamReady(recognizer, stream) != 0) SherpaOnnxDecodeOnlineStream(recognizer, stream);
            IntPtr result = SherpaOnnxGetOnlineStreamResult(recognizer, stream);
            if (result == IntPtr.Zero) return "";
            try
            {
                IntPtr text = Marshal.ReadIntPtr(result); // first field: UTF-8
                int n = 0;
                while (text != IntPtr.Zero && Marshal.ReadByte(text, n) != 0) n++;
                var bytes = new byte[n];
                if (n > 0) Marshal.Copy(text, bytes, 0, n);
                return Tidy(Encoding.UTF8.GetString(bytes));
            }
            finally { SherpaOnnxDestroyOnlineRecognizerResult(result); }
        }

        // The model writes in capitals.
        static string Tidy(string s)
        {
            s = s.Trim().ToLowerInvariant();
            return System.Text.RegularExpressions.Regex.Replace(s, @"\bi\b", "I");
        }

        // The rest of the phrase, with some silence behind it so the last word is let out.
        public string Finish() { return Hear(new byte[16000]); }

        public void Dispose()
        {
            lock (gate)
            {
                if (stream == IntPtr.Zero) return;
                SherpaOnnxDestroyOnlineStream(stream); stream = IntPtr.Zero;
                streams--;
                IdleSoon();
            }
        }
    }
}
