using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Timer = System.Threading.Timer;
using System.Web.Script.Serialization;

namespace MacDock
{
    // Built-in Wi-Fi backend: drives a separately installed nekodrop (GPL-2.0, github.com/zheznanohana/nekodrop v2.4.2).
    // Its service owns the radio ("\\.\pipe\nekodrop"); its AirDrop engine (winawdl airdrop/engine.py, MIT) takes one JSON
    // command per line on stdin and writes one JSON event per line. Nothing of it is linked or shipped with MacDock.
    // Used only when nekodrop is installed. NOT yet run against a real install (see docs/airdrop-compatibility.md).
    sealed class NekoPeer { public string Id, Name, Model; }
    sealed class NekoOffer { public string Id, Sender, State; public List<string> Files = new List<string>(); public long? Total; public long Done; public bool Told; }

    sealed class NekoState
    {
        public bool Receiving, Looking, LinkUp;
        public string Problem;
        public readonly Dictionary<string, NekoPeer> Peers = new Dictionary<string, NekoPeer>();
        public readonly Dictionary<string, NekoOffer> Incoming = new Dictionary<string, NekoOffer>();
        public readonly Dictionary<string, NekoOffer> Outgoing = new Dictionary<string, NekoOffer>();
        const int Limit = 64; // peers and requests come from the air

        // One event line. False for anything that is not an engine event (its log lines, junk).
        public bool Apply(string line)
        {
            if (line == null || line.Length > 64 * 1024) return false;
            Dictionary<string, object> e;
            try { e = new JavaScriptSerializer { RecursionLimit = 16 }.DeserializeObject(line) as Dictionary<string, object>; }
            catch (Exception) { return false; }
            if (e == null) return false;
            string id = Text(e, "id");
            NekoOffer o;
            switch (Text(e, "event"))
            {
                case "ready": return true;
                case "link": LinkUp = Flag(e, "up"); return true;
                case "receiving": Receiving = Flag(e, "on"); Problem = Receiving ? null : Text(e, "reason"); return true;
                case "looking": Looking = Flag(e, "on"); if (!Looking) Peers.Clear(); return true;
                case "peer":
                    if (id != null && (Peers.ContainsKey(id) || Peers.Count < Limit)) Peers[id] = new NekoPeer { Id = id, Name = Text(e, "name"), Model = Text(e, "model") };
                    return true;
                case "peer_gone": if (id != null) Peers.Remove(id); return true;
                case "asked":
                    if (id == null || Incoming.Count >= Limit) return true;
                    o = new NekoOffer { Id = id, Sender = Text(e, "sender"), Total = Number(e, "total"), State = Flag(e, "waits") ? "waiting" : "accepted" };
                    object files; e.TryGetValue("files", out files);
                    if (files is IEnumerable && !(files is string))
                        foreach (object f in (IEnumerable)files)
                        {
                            var d = f as Dictionary<string, object>;
                            if (d != null && o.Files.Count < 1000) o.Files.Add(Text(d, "name"));
                        }
                    Incoming[id] = o; return true;
                case "answered": if (id != null && Incoming.TryGetValue(id, out o)) o.State = Text(e, "how"); return true;
                case "incoming": if (id != null && Incoming.TryGetValue(id, out o)) { o.State = "receiving"; o.Done = Number(e, "done") ?? o.Done; } return true;
                case "stored": if (id != null && Incoming.TryGetValue(id, out o)) o.State = "stored"; return true;
                case "lost": if (id != null && Incoming.TryGetValue(id, out o)) o.State = "failed"; return true;
                case "send":
                    if (id == null) return true;
                    if (!Outgoing.TryGetValue(id, out o)) { if (Outgoing.Count >= Limit) return true; Outgoing[id] = o = new NekoOffer { Id = id }; }
                    o.State = Text(e, "state"); o.Total = Number(e, "total") ?? o.Total; o.Done = Number(e, "done") ?? o.Done; return true;
                case "error": Problem = Text(e, "reason"); return true;
                case "settings": case "unwilling": return true;
                default: return false;
            }
        }

        static string Text(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) ? v as string : null; }
        static bool Flag(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v is bool && (bool)v; }
        static long? Number(Dictionary<string, object> d, string k)
        {
            object v; if (!d.TryGetValue(k, out v) || !(v is int || v is long || v is decimal)) return null;
            decimal n = Convert.ToDecimal(v); return n >= 0 && n <= long.MaxValue ? (long)n : (long?)null;
        }
    }

    // The engine runs only while receiving, looking for devices or transferring. All process and pipe work is off the UI thread.
    sealed class NekoDrop : IAirDropHelper
    {
        public static readonly NekoDrop Instance = new NekoDrop();
        public static string Root { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "nekodrop"); } }
        static string Python { get { return Path.Combine(Root, @"python\python.exe"); } }
        static string Engine { get { return Path.Combine(Root, @"airdrop\engine.py"); } }
        public static bool Installed { get { return File.Exists(Python) && File.Exists(Engine); } }
        public static string Folder { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"Downloads\AirDrop"); } }
        // Opt-in (dock.txt "airdrop-engine", off by default): the separately installed engine never starts without it.
        public static bool Allowed { get { return SetCfg.GetBool("airdrop-engine", false); } }

        public readonly NekoState State = new NekoState(); // read and changed under lock (State)
        public volatile int Version;                       // moves with every change, for open panels
        readonly object sync = new object();
        Process engine;
        Timer expiry, touch;
        volatile bool receiving, looking;
        int sends;
        public static string Command(string verb, params object[] pairs)
        {
            var d = new Dictionary<string, object> { { "do", verb } };
            for (int i = 0; i + 1 < pairs.Length; i += 2) d[(string)pairs[i]] = pairs[i + 1];
            return new JavaScriptSerializer().Serialize(d);
        }

        // Standard Windows argument quoting: backslashes before a quote are doubled.
        static string Quote(string s)
        {
            var b = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in s)
            {
                if (c == '\\') { slashes++; continue; }
                b.Append('\\', c == '"' ? slashes * 2 + 1 : slashes).Append(c); slashes = 0;
            }
            return b.Append('\\', slashes * 2).Append('"').ToString();
        }

        public bool StartReceiving(TimeSpan duration)
        {
            if (!Installed || !Allowed) return false;
            receiving = true;
            if (expiry != null) expiry.Dispose();
            expiry = new Timer(_ => { var s = AirDrop.Service.State; }, null, duration + TimeSpan.FromSeconds(1), Timeout.InfiniteTimeSpan);
            Queue(EnsureEngine);
            return true;
        }

        // Receiving off or expired. A transfer already accepted is left to finish.
        public void StopReceiving() { receiving = false; if (expiry != null) { expiry.Dispose(); expiry = null; } Queue(Settle); }

        public void Look(bool on)
        {
            if (!Installed || !Allowed) return;
            looking = on;
            Queue(() => { if (on) { EnsureEngine(); Send(Command("look", "on", true)); } else { Send(Command("look", "on", false)); Settle(); } });
        }

        public void SendFiles(string peer, string[] files)
        {
            string id = "m" + Interlocked.Increment(ref sends);
            lock (State) State.Outgoing[id] = new NekoOffer { Id = id, State = "starting", Sender = State.Peers.ContainsKey(peer) ? State.Peers[peer].Name : null };
            Queue(() => { EnsureEngine(); Send(Command("send", "id", id, "peer", peer, "files", files)); });
        }

        public void Cancel(string id) { Queue(() => Send(Command("cancel", "id", id))); }

        public static bool Finished(string state) { return state == "stored" || state == "sent" || state == "failed" || state == "cancelled" || state == "declined"; }

        bool Busy()
        {
            lock (State)
                return State.Outgoing.Values.Any(o => !Finished(o.State)) || State.Incoming.Values.Any(o => o.State == "accepted" || o.State == "receiving" || o.State == "waiting");
        }

        void Queue(Action work)
        {
            Task.Run(() =>
            {
                lock (sync)
                {
                    try { work(); }
                    catch (Exception ex) { lock (State) State.Problem = ex.Message; Program.Log("airdrop: " + ex.Message); }
                }
                Version++;
            });
        }

        // Every incoming transfer waits for Accept: --take-all is never passed.
        void EnsureEngine()
        {
            if (!Allowed || (engine != null && !engine.HasExited)) return;
            if (!Service(Command("mode", "mode", "ondemand")) || !Service(Command("wake")))
            {
                receiving = false;
                lock (State) State.Problem = "The AirDrop radio service is not answering";
                return;
            }
            Directory.CreateDirectory(Folder);
            var psi = new ProcessStartInfo(Python, "-I -u " + Quote(Engine) + " --name " + Quote(Environment.MachineName) + " --outdir " + Quote(Folder))
            { UseShellExecute = false, CreateNoWindow = false, RedirectStandardInput = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 };
            psi.EnvironmentVariables["PATH"] = Path.Combine(Root, "openssl") + ";" + psi.EnvironmentVariables["PATH"];
            psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            lock (State) { State.Problem = null; State.Peers.Clear(); State.Incoming.Clear(); }
            engine = Process.Start(psi);
            engine.OutputDataReceived += (s, e) => OnLine(e.Data);
            engine.BeginOutputReadLine();
            touch = new Timer(_ => Queue(() => Service(Command("touch"))), null, 10000, 10000); // keeps the on-demand radio held
        }

        void OnLine(string line)
        {
            if (line == null) { receiving = false; lock (State) foreach (var o in State.Outgoing.Values) if (!Finished(o.State)) o.State = "failed"; Queue(Settle); return; }
            NekoOffer ask = null, done = null;
            lock (State)
            {
                var before = State.Incoming.Keys.ToList();
                if (!State.Apply(line)) return;
                ask = State.Incoming.Values.FirstOrDefault(o => !before.Contains(o.Id) && o.State == "waiting");
                done = State.Incoming.Values.Concat(State.Outgoing.Values).FirstOrDefault(o => (o.State == "stored" || o.State == "sent") && !o.Told);
                if (done != null) done.Told = true;
            }
            Version++;
            if (ask != null) Prompt(ask);
            if (done != null) IslandForm.ImageToast(done.State == "sent" ? "AirDrop sent" : "AirDrop received", done.State == "sent" ? (done.Sender ?? "") : "Saved in Downloads\\AirDrop", true);
            Queue(Settle);
        }

        // Declined at once when receiving is off; otherwise the owner chooses, with No as the default button.
        void Prompt(NekoOffer o)
        {
            if (!receiving) { Queue(() => Send(Command("answer", "id", o.Id, "accept", false))); return; }
            var t = new Thread(() =>
            {
                string names = string.Join("\r\n", o.Files.Take(6).Select(f => Clean(f)).ToArray()) + (o.Files.Count > 6 ? "\r\n+" + (o.Files.Count - 6) + " more" : "");
                string size = o.Total == null ? "" : "\r\nSize: " + (o.Total.Value / 1048576.0).ToString("0.0") + " MB";
                bool yes = MessageBox.Show("\"" + Clean(o.Sender) + "\" (unverified name) wants to send you " + o.Files.Count + (o.Files.Count == 1 ? " file" : " files") + ":\r\n\r\n" + names + size + "\r\n\r\nAccept?\r\nSaved to: " + Folder,
                    "AirDrop", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2, (MessageBoxOptions)0x40000) == DialogResult.Yes;
                Queue(() => Send(Command("answer", "id", o.Id, "accept", yes)));
            }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        // Names come from the air: no control characters or direction overrides, and not endless.
        internal static string Clean(string s)
        {
            var b = new StringBuilder();
            foreach (char c in s ?? "Unknown") if (!char.IsControl(c) && !(c >= '\u202A' && c <= '\u202E') && !(c >= '\u2066' && c <= '\u2069') && b.Length < 60) b.Append(c);
            return b.ToString();
        }

        void Settle() { if (!receiving && !looking && !Busy()) Close(); }

        // On dock exit too, so the card goes back to Intel's driver.
        public void Shutdown() { receiving = looking = false; lock (sync) { try { Close(); } catch (Exception ex) { Program.Log("airdrop: " + ex.Message); } } }

        void Close()
        {
            if (touch != null) { touch.Dispose(); touch = null; }
            if (engine == null) return;
            Send(Command("quit"));
            if (!engine.WaitForExit(3000)) engine.Kill();
            engine.Dispose(); engine = null;
            lock (State) { State.Receiving = State.Looking = false; State.Peers.Clear(); }
            Service(Command("stop")); // gives the card back to Intel's driver
        }

        void Send(string command)
        {
            if (engine == null || engine.HasExited) return;
            byte[] b = Encoding.UTF8.GetBytes(command + "\n");
            engine.StandardInput.BaseStream.Write(b, 0, b.Length);
            engine.StandardInput.BaseStream.Flush();
        }
        static bool Service(string command)
        {
            try
            {
                using (var p = new NamedPipeClientStream(".", "nekodrop", PipeDirection.InOut, PipeOptions.Asynchronous))
                {
                    p.Connect(2000);
                    byte[] b = Encoding.UTF8.GetBytes(command + "\n");
                    p.Write(b, 0, b.Length); p.Flush();
                    return true;
                }
            }
            catch (TimeoutException) { return false; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }
}
