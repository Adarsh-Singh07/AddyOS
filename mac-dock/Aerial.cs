// Aerial video wallpapers: a bundled list of clip addresses (aerial_catalog.txt, no video is shipped), downloads that
// can pause and resume into <install folder>\aerial, and a first-frame picture for each finished clip. The network is
// used only after the user presses Download or Resume.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media.Editing;
using Windows.Storage;
using Windows.Storage.Streams;

namespace MacDock
{
    static class Aerial
    {
        public enum State { None, Queued, Downloading, Paused, Ready, Failed }

        public sealed class Clip
        {
            public string Url, Name, Time, Category, File;
            public State Now;
            public long Done, Total;
            public string Error;
            internal CancellationTokenSource Stop;
        }

        public static readonly string[] Categories = { "All", "Landscapes", "Cities", "Space", "Underwater" };
        public static readonly string[] Times = { "Any time", "day", "night", "sunset" };
        public static readonly int[] CapsGb = { 2, 5, 10, 20, 50 };

        public static bool Wanted { get { return SetCfg.GetBool("wallpaper-aerial", false); } }
        public static int CapGb { get { int n; return int.TryParse(SetCfg.Get("wallpaper-aerial-cap"), out n) && n > 0 ? n : 5; } }
        public static string Dir { get { return WpPlace.Folder(WpPlace.Clips); } }
        public static string PathOf(Clip c) { return WpPlace.Find(WpPlace.Clips, c.File) ?? Path.Combine(Dir, c.File); }
        public static string Still(Clip c) { return Path.ChangeExtension(PathOf(c), ".jpg"); }
        static string Part(Clip c) { return Path.Combine(Dir, c.File) + ".part"; }

        // The download location changed or a drive came or went: look again at every clip that isn't downloading.
        public static void Rescan()
        {
            foreach (Clip c in All)
            {
                if (c.Now == State.Downloading || c.Now == State.Queued) continue;
                if (WpPlace.Find(WpPlace.Clips, c.File) != null) c.Now = State.Ready;
                else if (WpPlace.ChosenReachable && System.IO.File.Exists(Part(c))) { c.Now = State.Paused; c.Done = new FileInfo(Part(c)).Length; }
                else { c.Now = State.None; c.Done = 0; }
            }
            Tell();
        }

        public static event Action Changed; // a clip changed state (raised off the UI thread)

        static List<Clip> clips;
        static readonly object gate = new object();
        static int running;

        public static List<Clip> All
        {
            get
            {
                lock (gate)
                {
                    if (clips != null) return clips;
                    var list = new List<Clip>();
                    string[] prefixes = { "http://sylvan.apple.com/itunes-assets/Aerials116/v4/97/e9/06/", "http://sylvan.apple.com/itunes-assets/Aerials116/v4/e6/1a/ca/" };
                    using (Stream s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("aerial_catalog.txt"))
                    using (var r = new StreamReader(s))
                        for (string line = r.ReadLine(); line != null; line = r.ReadLine())
                        {
                            string[] p = line.Split('|');
                            if (p.Length != 5) continue;
                            var c = new Clip { Url = prefixes[p[0] == "2" ? 1 : 0] + p[1], Name = p[2], Time = p[3], Category = p[4], File = Path.GetFileName(p[1]) };
                            if (WpPlace.Find(WpPlace.Clips, c.File) != null) c.Now = State.Ready;
                            else if (WpPlace.ChosenReachable && System.IO.File.Exists(Part(c))) { c.Now = State.Paused; c.Done = new FileInfo(Part(c)).Length; }
                            list.Add(c);
                        }
                    return clips = list;
                }
            }
        }

        public static long Used
        {
            get
            {
                long n = 0;
                foreach (string dir in WpPlace.Readable(WpPlace.Clips)) if (Directory.Exists(dir)) foreach (var f in new DirectoryInfo(dir).GetFiles()) n += f.Length;
                return n;
            }
        }

        static void Tell() { var h = Changed; if (h != null) h(); }

        // Download or resume. Two run at a time; the rest wait.
        public static void Start(Clip c)
        {
            lock (gate)
            {
                if (!Wanted || c.Now == State.Ready || c.Now == State.Downloading || c.Now == State.Queued) return;
                c.Now = State.Queued; c.Error = null;
            }
            Pump();
            Tell();
        }

        static void Pump()
        {
            lock (gate)
                foreach (Clip c in All)
                {
                    if (running >= 2) return;
                    if (c.Now != State.Queued) continue;
                    running++;
                    c.Now = State.Downloading;
                    c.Stop = new CancellationTokenSource();
                    Clip clip = c;
                    CancellationToken token = c.Stop.Token;
                    Task.Run(() => Run(clip, token));
                }
        }

        public static void Pause(Clip c)
        {
            lock (gate)
            {
                if (c.Now == State.Queued) c.Now = State.Paused;
                else if (c.Now == State.Downloading) { c.Now = State.Paused; c.Stop.Cancel(); }
                else return;
            }
            Tell();
        }

        public static void PauseAll() { foreach (Clip c in All) Pause(c); }

        public static void Delete(Clip c)
        {
            Pause(c);
            Task.Run(() =>
            {
                // a cancelled download may need a moment to let go of its file
                for (int i = 0; i < 20; i++)
                {
                    try
                    {
                        System.IO.File.Delete(Part(c)); System.IO.File.Delete(PathOf(c)); System.IO.File.Delete(Still(c));
                        c.Now = State.None; c.Done = c.Total = 0; c.Error = null;
                        break;
                    }
                    catch (Exception ex) { if (i == 19) Program.Log(ex); else Thread.Sleep(250); }
                }
                Tell();
            });
        }

        static HttpClient client;

        // HTTPS first. Apple's video host presents a certificate for another name, so that one host alone falls back to HTTP.
        static async Task<HttpResponseMessage> Request(Clip c, long from, CancellationToken stop)
        {
            if (client == null)
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            }
            Uri http = new Uri(c.Url);
            var secure = new UriBuilder(http) { Scheme = "https", Port = 443 }.Uri;
            foreach (Uri u in new[] { secure, http })
            {
                if (u.Scheme == "http" && u.Host != "sylvan.apple.com") break;
                var m = new HttpRequestMessage(HttpMethod.Get, u);
                if (from > 0) m.Headers.Range = new RangeHeaderValue(from, null);
                try
                {
                    var head = CancellationTokenSource.CreateLinkedTokenSource(stop);
                    head.CancelAfter(30000);
                    return await client.SendAsync(m, HttpCompletionOption.ResponseHeadersRead, head.Token);
                }
                catch (HttpRequestException) { if (u.Scheme == "http") throw; }
            }
            throw new HttpRequestException("no secure connection to " + http.Host);
        }

        static async Task Run(Clip c, CancellationToken stop)
        {
            try
            {
                if (!WpPlace.ChosenReachable) throw new IOException("The download location is offline. Reconnect it or choose another.");
                Directory.CreateDirectory(Dir);
                long from = System.IO.File.Exists(Part(c)) ? new FileInfo(Part(c)).Length : 0;
                using (HttpResponseMessage reply = await Request(c, from, stop))
                {
                    reply.EnsureSuccessStatusCode();
                    if (reply.StatusCode != HttpStatusCode.PartialContent) from = 0; // the whole file again
                    long left = reply.Content.Headers.ContentLength ?? 0;
                    c.Total = from + left; c.Done = from;
                    if (Used + left > CapGb * 1073741824L) throw new IOException("Storage limit of " + CapGb + " GB reached. Delete a clip or raise the limit.");
                    using (Stream src = await reply.Content.ReadAsStreamAsync())
                    using (var dst = new FileStream(Part(c), from > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 16, true))
                    using (stop.Register(() => src.Dispose()))
                    {
                        var buffer = new byte[1 << 17];
                        for (;;)
                        {
                            var stall = CancellationTokenSource.CreateLinkedTokenSource(stop);
                            Task<int> read = src.ReadAsync(buffer, 0, buffer.Length, stop);
                            if (await Task.WhenAny(read, Task.Delay(60000, stall.Token)) != read) { stop.ThrowIfCancellationRequested(); throw new IOException("The connection stalled."); }
                            stall.Cancel();
                            int n = await read;
                            if (n == 0) break;
                            await dst.WriteAsync(buffer, 0, n, stop);
                            c.Done += n;
                        }
                    }
                }
                if (c.Total > 0 && c.Done < c.Total) throw new IOException("The download ended early.");
                System.IO.File.Move(Part(c), Path.Combine(Dir, c.File));
                try { FirstFrame(c); } catch (Exception ex) { Program.Log(ex); }
                c.Now = State.Ready;
                Program.Log("Aerial downloaded: " + c.Name + " " + c.Done + " bytes");
            }
            catch (Exception ex)
            {
                if (!stop.IsCancellationRequested)
                {
                    c.Now = State.Failed;
                    c.Error = ex is IOException ? ex.Message : "Couldn't download. Check the connection and press Resume.";
                    Program.Log(ex);
                }
            }
            finally
            {
                lock (gate) running--;
                Pump();
                Tell();
            }
        }

        // The clip's first frame as <name>.jpg: its thumbnail and the Windows picture under the video.
        public static void FirstFrame(Clip c)
        {
            StorageFile file = WinRt.Wait(StorageFile.GetFileFromPathAsync(PathOf(c)));
            MediaClip clip = WinRt.Wait(MediaClip.CreateFromFileAsync(file));
            var movie = new MediaComposition();
            movie.Clips.Add(clip);
            using (var picture = WinRt.Wait(movie.GetThumbnailAsync(TimeSpan.Zero, 1920, 1080, VideoFramePrecision.NearestFrame)))
            using (var reader = new DataReader(picture.GetInputStreamAt(0)))
            {
                var data = new byte[picture.Size];
                data = WinRt.Read(reader, (uint)data.Length);
                using (var ms = new MemoryStream(data))
                using (var b = new Bitmap(ms)) b.Save(Still(c), System.Drawing.Imaging.ImageFormat.Jpeg);
            }
        }
    }
}
