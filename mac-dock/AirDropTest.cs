using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Threading.Tasks;

namespace MacDock
{
    // "MacDock.exe --airdrop-selftest": coordinator and pipe framing only. This says nothing about Apple interoperability.
    // Writes %APPDATA%\MacDock\airdrop-selftest.log; exit code = number of failures.
    static class AirDropTest
    {
        sealed class FakeHelper : IAirDropHelper
        {
            public bool Works = true; public int Stops;
            public bool StartReceiving(TimeSpan d) { return Works; }
            public void StopReceiving() { Stops++; }
        }

        static int failures;
        static StreamWriter log;

        static void Check(bool ok, string what) { if (!ok) failures++; log.WriteLine((ok ? "PASS " : "FAIL ") + what); }

        static bool Rejects(byte[] raw)
        {
            try { AirDropPipe.Read(new MemoryStream(raw)); return false; }
            catch (InvalidDataException) { return true; }
        }

        static byte[] Frame(string json)
        {
            byte[] b = System.Text.Encoding.UTF8.GetBytes(json);
            var f = new byte[4 + b.Length];
            BitConverter.GetBytes(b.Length).CopyTo(f, 0); b.CopyTo(f, 4);
            return f;
        }

        public static int Run()
        {
            using (log = new StreamWriter(Path.Combine(AppPaths.DataDir, "airdrop-selftest.log")))
            {
                try { Tests(); } catch (Exception ex) { Check(false, ex.ToString()); }
                log.WriteLine(failures + " failure(s)");
            }
            return failures;
        }

        // Event lines shaped as winawdl's engine.py (0db7031) writes them. Written from its source, not captured from a run.
        static void NekoDropTests()
        {
            var s = new NekoState();
            s.Apply("{\"event\":\"peer\",\"id\":\"p1\",\"name\":\"iPhone\",\"model\":null}");
            Check(s.Peers.Count == 1 && s.Peers["p1"].Name == "iPhone", "peer found");
            s.Apply("{\"event\":\"peer_gone\",\"id\":\"p1\"}");
            Check(s.Peers.Count == 0, "peer lost");
            s.Apply("{\"event\":\"asked\",\"id\":\"r1\",\"sender\":\"iPhone\",\"files\":[{\"name\":\"a.jpg\",\"size\":5}],\"total\":5,\"waits\":true}");
            Check(s.Incoming["r1"].State == "waiting" && s.Incoming["r1"].Files[0] == "a.jpg", "incoming request waits for an answer");
            s.Apply("{\"event\":\"incoming\",\"id\":\"r1\",\"done\":3,\"total\":5}");
            s.Apply("{\"event\":\"stored\",\"id\":\"r1\",\"folder\":\"x\",\"names\":[]}");
            Check(s.Incoming["r1"].Done == 3 && s.Incoming["r1"].State == "stored", "incoming progress and completion");
            s.Apply("{\"event\":\"send\",\"id\":\"s1\",\"state\":\"failed\",\"reason\":\"gone\"}");
            Check(s.Outgoing["s1"].State == "failed", "send failure");
            Check(!s.Apply("log text") && !s.Apply("[1]") && !s.Apply(null) && !s.Apply("{\"event\":\"run\"}"), "junk lines ignored");
            Check(NekoDrop.Command("answer", "id", "r1", "accept", false) == "{\"do\":\"answer\",\"id\":\"r1\",\"accept\":false}", "answer command");
            Check(NekoDrop.Clean("a\r\nb\u202Ec") == "abc", "names from the air are cleaned");
            s.Apply("{\"event\":\"peer\",\"id\":\"p2\",\"name\":\"Test phone\"}");
            var rows = Panels.AirDropRows(s, AirDropState.Discoverable, TimeSpan.FromSeconds(545));
            Check(rows.Any(r => r.Text == "Test phone") && rows.Any(r => r.Sub == "Everyone, 9:05 left"), "MOCK panel rows: countdown and device");
            Check(!Panels.AirDropRows(new NekoState(), AirDropState.Off, TimeSpan.Zero).Any(r => r.Text == "Test phone"), "MOCK panel rows: no invented devices");
        }

        static void Tests()
        {
            var none = AirDrop.Describe(new[] { @"USB\VID_8087&PID_0029\1", @"PCI\VEN_8086&DEV_27230&X" }, false);
            Check(none.Adapter == null && none.BuiltIn == null && !none.Ready, "other devices are not AirDrop radios");
            var ax = AirDrop.Describe(new[] { @"PCI\VEN_8086&DEV_2723&SUBSYS_00848086&REV_1A\4" }, true);
            Check(ax.BuiltIn == "Intel AX200" && ax.Ready, "AX200 with the engine present is ready");
            Check(!AirDrop.Describe(new[] { @"PCI\VEN_8086&DEV_2723&X" }, false).Ready, "AX200 without the engine is not ready");
            NekoDropTests();
            var t3u = AirDrop.Describe(new[] { @"USB\VID_2357&PID_012E\1" }, false);
            Check(t3u.Adapter != null && !t3u.Ready, "known adapter detected but not ready without an engine");
            Check(!AirDrop.Service.ReceiveForEveryone() && AirDrop.Service.State == AirDropState.Unsupported, "production service stays unsupported");
            log.WriteLine("INFO this PC: " + AirDrop.PresentIds("USB").Length + " USB device(s), built-in = " + (AirDrop.Detect().BuiltIn ?? "none") + ", nekodrop installed = " + NekoDrop.Installed);

            DateTime t = new DateTime(2026, 1, 1);
            var cap = new AirDropCapability { Ready = true };
            var h = new FakeHelper();
            var c = new AirDropCoordinator(() => cap, h, () => t);
            Check(c.State == AirDropState.Off, "starts off");
            Check(c.ReceiveForEveryone() && c.State == AirDropState.Discoverable && c.Remaining == TimeSpan.FromMinutes(10), "receive for 10 minutes");
            t = t.AddMinutes(10);
            Check(c.State == AirDropState.Off && h.Stops == 1, "expires and stops the helper");
            c.ReceiveForEveryone(); cap.Ready = false;
            Check(c.State == AirDropState.Unsupported && h.Stops == 2, "adapter removed while receiving");
            cap.Ready = true; h.Works = false;
            Check(!c.ReceiveForEveryone() && c.State == AirDropState.Error, "helper start failure is an error");
            c.TurnOff();
            Check(c.State == AirDropState.Off, "turn off clears the error");

            string name = "MacDock.AirDrop.test." + Guid.NewGuid().ToString("N");
            using (var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
            using (var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous))
            {
                Task echo = Task.Run(() => { server.WaitForConnection(); AirDropPipe.Write(server, AirDropPipe.Read(server)); });
                client.Connect(3000);
                AirDropPipe.Write(client, new AirDropMessage { v = 1, id = "1", type = "hello" });
                AirDropMessage back = AirDropPipe.Read(client);
                Check(back.id == "1" && back.type == "hello" && echo.Wait(3000), "pipe round trip");
            }
            Check(AirDropPipe.Read(new MemoryStream()) == null, "clean close");
            Check(Rejects(new byte[] { 1, 0 }), "truncated header");
            Check(Rejects(new byte[] { 255, 255, 255, 127 }), "oversized length");
            Check(Rejects(new byte[] { 5, 0, 0, 0, 123 }), "truncated body");
            Check(Rejects(Frame("not json")), "bad json");
            Check(Rejects(Frame("{\"v\":2,\"id\":\"1\",\"type\":\"hello\"}")), "wrong version");
            Check(Rejects(Frame("{\"v\":1,\"id\":\"1\",\"type\":\"run_command\"}")), "unknown type");
        }
    }
}
