using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace MacDock
{
    // "File Share": a small web page on this PC that any phone or computer (iPhone, Android, Mac, PC) opens in its browser (QR or typed address), to download the chosen files or
    // upload its own. (Real AirDrop needs Apple's AWDL radio protocol, which Windows Wi-Fi drivers do not provide.)
    // Off until the user turns it on; it listens only while the share window is open, only on the LAN address, only answers
    // private addresses, and every request must carry the random key from the QR code.
    sealed class PhoneShareServer : IDisposable
    {
        public const string Key = "phone-share";
        public static bool Enabled { get { return SetCfg.GetBool(Key, false); } set { SetCfg.SetBool(Key, value); } }

        const int MaxClients = 8;
        readonly object gate = new object();
        readonly List<KeyValuePair<string, string>> files = new List<KeyValuePair<string, string>>(); // shown name, full path
        readonly List<TcpClient> clients = new List<TcpClient>();
        TcpListener listener;
        string token;
        volatile bool stopped;
        int active;

        public readonly string SaveDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Device Share");
        public string Url { get; private set; }
        public volatile string Status = "Waiting for the other device";
        public volatile int Progress = -1; // percent of the running transfer, -1 = none
        public string Address { get; private set; } // short form to type; asks for Code
        public string Code { get; private set; }
        int wrong;
        public DateTime LastUse = DateTime.UtcNow;
        public bool Busy { get { return active > 0; } }

        public int Count { get { lock (gate) return files.Count; } }
        public string Summary
        {
            get
            {
                lock (gate)
                    return files.Count == 0 ? "No files yet: add or drop some to send"
                        : files.Count == 1 ? Path.GetFileName(files[0].Value) : files.Count + " files ready to download";
            }
        }

        public void Add(string[] paths)
        {
            var more = LocalSendNode.Expand(paths).Select(f => new KeyValuePair<string, string>(f.Value, f.Key)).ToList(); // folders become their files; Expand gives (path, name)
            lock (gate)
                foreach (var f in more)
                    if (!files.Any(x => string.Equals(x.Value, f.Value, StringComparison.OrdinalIgnoreCase))) files.Add(f);
        }

        // The LAN address the iPhone can reach: Wi-Fi first, then wired; adapters with a gateway before ones without (hotspot).
        static IPAddress LanAddress()
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && (n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 || n.NetworkInterfaceType == NetworkInterfaceType.Ethernet))
                .Select(n => new { n, p = n.GetIPProperties() })
                .OrderByDescending(x => x.p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
                .ThenByDescending(x => x.n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
                .SelectMany(x => x.p.UnicastAddresses.Select(u => u.Address))
                .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && Private(a) && a.GetAddressBytes()[0] != 169);
        }

        static bool Private(IPAddress a)
        {
            byte[] b = a.GetAddressBytes();
            return b.Length == 4 && (b[0] == 10 || b[0] == 127 || (b[0] == 172 && b[1] >= 16 && b[1] < 32) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254));
        }

        // False (with Status set) when there is no local network or no free port.
        public bool Start()
        {
            IPAddress ip = LanAddress();
            if (ip == null) { Status = "Connect this PC to the same Wi-Fi as the other device"; return false; }
            var random = new byte[16];
            using (var rng = RandomNumberGenerator.Create())
            {
                var four = new byte[4]; rng.GetBytes(four);
                Code = (100000 + BitConverter.ToUInt32(four, 0) % 900000).ToString();
                rng.GetBytes(random);
            }
            token = Convert.ToBase64String(random).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            for (int port = 53330; port < 53340 && listener == null; port++)
            {
                try { var l = new TcpListener(ip, port); l.Start(); listener = l; Address = ip + ":" + port; Url = "http://" + Address + "/" + token + "/"; }
                catch (SocketException ex) { Program.Log("phoneshare port " + port + ": " + ex.Message); }
            }
            if (listener == null) { Status = "No free network port"; return false; }
            new Thread(Accept) { IsBackground = true, Name = "phone-share" }.Start();
            Program.Log("phoneshare listening on " + ip);
            return true;
        }

        public void Dispose()
        {
            stopped = true;
            try { if (listener != null) listener.Stop(); } catch { }
            lock (gate) foreach (TcpClient c in clients.ToArray()) c.Close();
        }

        void Accept()
        {
            while (!stopped)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); } catch (Exception ex) { if (!stopped) Program.Log("phoneshare accept: " + ex.Message); return; }
                var from = c.Client.RemoteEndPoint as IPEndPoint;
                lock (gate)
                {
                    if (from == null || !Private(from.Address) || clients.Count >= MaxClients) { c.Close(); continue; }
                    clients.Add(c);
                }
                new Thread(() => Serve(c)) { IsBackground = true, Name = "phone-share-client" }.Start();
            }
        }

        void Serve(TcpClient c)
        {
            try
            {
                c.ReceiveTimeout = c.SendTimeout = 30000;
                using (NetworkStream s = c.GetStream()) Handle(s);
            }
            catch (Exception ex) { if (!stopped) Program.Log("phoneshare request: " + ex.Message); }
            finally { lock (gate) clients.Remove(c); c.Close(); }
        }

        void Handle(NetworkStream s)
        {
            // Headers: at most 8 KB within 15 s; bytes read past them belong to the body.
            var buf = new byte[8192];
            int have = 0, end = -1;
            DateTime until = DateTime.UtcNow.AddSeconds(15);
            while (end < 0)
            {
                int n = have < buf.Length && DateTime.UtcNow < until ? s.Read(buf, have, buf.Length - have) : 0;
                if (n <= 0) return;
                have += n;
                for (int i = 0; i + 3 < have && end < 0; i++)
                    if (buf[i] == 13 && buf[i + 1] == 10 && buf[i + 2] == 13 && buf[i + 3] == 10) end = i + 4;
            }
            string[] head = Encoding.ASCII.GetString(buf, 0, end).Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
            string[] first = head[0].Split(' ');
            if (first.Length >= 2 && first[0] == "GET" && (first[1] == "/" || first[1].StartsWith("/?c=", StringComparison.Ordinal))) { Enter(s, first[1]); return; }
            if (first.Length < 2 || !first[1].StartsWith("/" + token + "/", StringComparison.Ordinal)) { Reply(s, "404 Not Found", "text/plain", "Not found"); return; }
            string method = first[0], path = first[1].Substring(token.Length + 2);
            if (path != "count") LastUse = DateTime.UtcNow; // an open page polls "count": that alone is idle

            if (method == "GET" && path == "") Reply(s, "200 OK", "text/html; charset=utf-8", Page());
            else if (method == "GET" && path == "count") Reply(s, "200 OK", "text/plain", Count.ToString());
            else if (method == "GET" && path.StartsWith("f/", StringComparison.Ordinal)) Download(s, path.Substring(2));
            else if (method == "POST" && path.StartsWith("u?n=", StringComparison.Ordinal))
            {
                long length = -1;
                foreach (string h in head)
                    if (h.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) long.TryParse(h.Substring(15).Trim(), out length);
                if (length < 0) { Reply(s, "411 Length Required", "text/plain", "Length required"); return; }
                Upload(s, Uri.UnescapeDataString(path.Substring(4)), length, buf, end, have - end);
            }
            else Reply(s, "404 Not Found", "text/plain", "Not found");
        }

        // The typed address: the code shown on the PC leads to the keyed page. Five wrong codes end it for this session.
        void Enter(Stream s, string asked)
        {
            bool locked, right = false;
            lock (gate)
            {
                locked = wrong >= 5;
                if (!locked && asked.Length > 4) { right = asked.Substring(4) == Code; if (!right) wrong++; }
            }
            if (right) { Header(s, "303 See Other", "text/plain", 0, "Location: /" + token + "/\r\n"); return; }
            Reply(s, "200 OK", "text/html; charset=utf-8", "<!doctype html><meta charset=utf-8><meta name=viewport content=\"width=device-width,initial-scale=1\"><title>MacDock File Share</title>"
                + "<body style=\"font:17px -apple-system,sans-serif;text-align:center;padding:40px 16px\">"
                + (locked ? "<p>Too many wrong codes. Stop File Share on the PC and open it again.</p>"
                    : "<p>" + (asked.Length > 4 ? "Wrong code. " : "") + "Enter the code shown on the PC.</p><form><input name=c inputmode=numeric maxlength=6 autocomplete=off style=\"font-size:28px;width:6em;text-align:center\"> <button style=\"font-size:20px\">Open</button></form>"));
        }

        static void Header(Stream s, string status, string type, long length, string extra)
        {
            byte[] h = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nContent-Type: " + type + "\r\nContent-Length: " + length
                + "\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\n" + extra + "\r\n");
            s.Write(h, 0, h.Length);
        }

        static void Reply(Stream s, string status, string type, string body)
        {
            byte[] b = Encoding.UTF8.GetBytes(body);
            Header(s, status, type, b.Length, "");
            s.Write(b, 0, b.Length);
        }

        void Download(Stream s, string index)
        {
            int i;
            string path = null;
            lock (gate) if (int.TryParse(index, out i) && i >= 0 && i < files.Count) path = files[i].Value;
            if (path == null || !File.Exists(path)) { Reply(s, "404 Not Found", "text/plain", "Not found"); return; }
            string name = Path.GetFileName(path);
            Interlocked.Increment(ref active);
            try
            {
                using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    Header(s, "200 OK", "application/octet-stream", f.Length, "Content-Disposition: attachment; filename*=UTF-8''" + Uri.EscapeDataString(name) + "\r\n");
                    Status = "Sending " + name;
                    Copy(f, s, f.Length, name, "Sending ");
                    Status = "Sent " + name;
                }
            }
            catch { Status = "Sending stopped: " + name; throw; }
            finally { Progress = -1; Interlocked.Decrement(ref active); LastUse = DateTime.UtcNow; }
        }

        void Copy(Stream from, Stream to, long total, string name, string verb)
        {
            var chunk = new byte[128 * 1024];
            long done = 0;
            while (done < total)
            {
                int n = from.Read(chunk, 0, (int)Math.Min(chunk.Length, total - done));
                if (n <= 0) throw new IOException("connection closed early");
                to.Write(chunk, 0, n);
                done += n;
                Progress = (int)(done * 100 / total);
                Status = verb + name + "  " + Progress + "%";
                LastUse = DateTime.UtcNow;
            }
        }

        static string SafeName(string name)
        {
            foreach (char bad in Path.GetInvalidFileNameChars()) name = name.Replace(bad, '_');
            name = name.Trim().TrimEnd('.', ' ').TrimStart('.');
            if (name.Length > 150) name = name.Substring(name.Length - 150);
            if (name.Length == 0) return "file";
            string stem = name.Split('.')[0].Trim().ToUpperInvariant();
            bool device = stem == "CON" || stem == "PRN" || stem == "AUX" || stem == "NUL"
                || (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3]));
            return device ? "_" + name : name;
        }

        void Upload(Stream s, string asked, long length, byte[] buf, int offset, int extra)
        {
            string name = SafeName(asked);
            Directory.CreateDirectory(SaveDir);
            if (length > new DriveInfo(Path.GetPathRoot(SaveDir)).AvailableFreeSpace - (200L << 20)) { Reply(s, "507 Insufficient Storage", "text/plain", "Not enough space"); return; }
            string part = Path.Combine(SaveDir, Guid.NewGuid().ToString("N") + ".part");
            Interlocked.Increment(ref active);
            try
            {
                using (var f = new FileStream(part, FileMode.CreateNew, FileAccess.Write))
                {
                    int head = (int)Math.Min(extra, length);
                    f.Write(buf, offset, head);
                    if (length > head) Copy(s, f, length - head, name, "Receiving ");
                }
                string target;
                lock (gate)
                {
                    target = Path.Combine(SaveDir, name);
                    for (int i = 2; File.Exists(target) || Directory.Exists(target); i++)
                        target = Path.Combine(SaveDir, Path.GetFileNameWithoutExtension(name) + " (" + i + ")" + Path.GetExtension(name));
                    File.Move(part, target);
                }
                Status = "Received " + Path.GetFileName(target);
                Program.Log("phoneshare received a file, " + length + " bytes");
                Reply(s, "200 OK", "text/plain", "OK");
            }
            catch { Status = "Receiving stopped: " + name; throw; }
            finally
            {
                if (File.Exists(part)) try { File.Delete(part); } catch (Exception ex) { Program.Log("phoneshare cleanup: " + ex.Message); }
                Progress = -1; Interlocked.Decrement(ref active); LastUse = DateTime.UtcNow;
            }
        }

        string Page()
        {
            var list = new StringBuilder();
            int count;
            lock (gate)
            {
                count = files.Count;
                for (int i = 0; i < count; i++)
                    list.Append("<a class=row href=\"f/" + i + "\"><span>" + WebUtility.HtmlEncode(files[i].Key) + "</span><b>Download</b></a>");
            }
            return "<!doctype html><html><head><meta charset=utf-8><meta name=viewport content=\"width=device-width,initial-scale=1\"><title>MacDock File Share</title><style>"
                + ":root{color-scheme:light dark}body{font:17px -apple-system,sans-serif;margin:0 auto;max-width:560px;padding:24px 16px}h1{font-size:28px}h2{font-size:13px;opacity:.6;text-transform:uppercase}"
                + ".row{display:flex;gap:12px;justify-content:space-between;padding:14px;margin:6px 0;border-radius:12px;background:#8882;color:inherit;text-decoration:none}.row span{overflow-wrap:anywhere}b{color:#0a84ff}"
                + "label{display:block;text-align:center;background:#0a84ff;color:#fff;border-radius:14px;padding:15px;font-weight:600}input{display:none}</style></head><body>"
                + "<h1>" + WebUtility.HtmlEncode(Environment.MachineName) + "</h1>"
                + (count > 0 ? "<h2>From this PC</h2>" + list : "")
                + "<h2>To this PC</h2><label>Choose or drop photos and files<input type=file multiple id=pick></label><div id=out></div><script>"
                + "var busy=false;pick.onchange=function(){send(pick.files)};ondragover=function(e){e.preventDefault()};ondrop=function(e){e.preventDefault();send(e.dataTransfer.files)};" // drop: Mac and PC browsers
                + "async function send(files){busy=true;for(const f of Array.from(files)){const d=document.createElement('div');d.className='row';out.appendChild(d);"
                + "await new Promise(function(ok){const x=new XMLHttpRequest();x.open('POST','u?n='+encodeURIComponent(f.name));"
                + "x.upload.onprogress=function(e){d.textContent=f.name+'  '+Math.floor(e.loaded*100/(e.total||1))+'%'};"
                + "x.onload=function(){d.textContent=f.name+(x.status==200?'  sent':'  failed');ok()};x.onerror=function(){d.textContent=f.name+'  failed';ok()};x.send(f)})}busy=false;pick.value=''};"
                + "setInterval(function(){if(!busy)fetch('count').then(function(r){return r.text()}).then(function(t){if(t!='" + count + "')location.reload()}).catch(function(){})},3000)"
                + "</script></body></html>";
        }
    }
}
