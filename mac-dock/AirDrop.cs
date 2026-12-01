using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace MacDock
{
    // Native Apple AirDrop: hardware detection and the receive-mode state machine. No radio engine ships yet, so the
    // production service always reports why it is unavailable. See docs/airdrop-compatibility.md.
    enum AirDropState { Unsupported, Off, Discoverable, Error }

    sealed class AirDropCapability
    {
        public string BuiltIn;   // built-in card the nekodrop backend can drive, or null
        public string Adapter;   // supported USB adapter that is plugged in, or null
        public bool Ready;       // built-in card and engine are both present (not proof that transfers work)
        public string Reason;    // what is missing, in words for the panel
    }

    // The helper process (MacDock.AirDrop.exe) will implement this over AirDropPipe. There is no implementation yet.
    interface IAirDropHelper
    {
        bool StartReceiving(TimeSpan duration);
        void StopReceiving();
    }

    sealed class AirDropCoordinator
    {
        public static readonly TimeSpan ReceiveWindow = TimeSpan.FromMinutes(10);
        readonly Func<AirDropCapability> detect;
        readonly IAirDropHelper helper;
        readonly Func<DateTime> now;
        readonly object gate = new object();
        DateTime until;
        bool receiving, failed;

        public AirDropCoordinator(Func<AirDropCapability> detect, IAirDropHelper helper, Func<DateTime> now)
        {
            this.detect = detect; this.helper = helper; this.now = now;
        }

        public AirDropState State
        {
            get
            {
                lock (gate)
                {
                    AirDropCapability c = detect();
                    if (!c.Ready || helper == null) { Stop(); return AirDropState.Unsupported; }
                    if (receiving && now() >= until) Stop();
                    return failed ? AirDropState.Error : receiving ? AirDropState.Discoverable : AirDropState.Off;
                }
            }
        }

        public TimeSpan Remaining { get { lock (gate) return receiving && until > now() ? until - now() : TimeSpan.Zero; } }

        // "Everyone for 10 Minutes". False (and nothing advertised) unless an engine really started.
        public bool ReceiveForEveryone()
        {
            lock (gate)
            {
                if (State == AirDropState.Unsupported) return false;
                bool ok;
                try { ok = helper.StartReceiving(ReceiveWindow); } catch (Exception) { ok = false; }
                failed = !ok; receiving = ok;
                if (ok) until = now() + ReceiveWindow;
                return ok;
            }
        }

        public void TurnOff() { lock (gate) { failed = false; Stop(); } }

        void Stop()
        {
            if (!receiving) return;
            receiving = false;
            if (helper != null) try { helper.StopReceiving(); } catch (Exception) { failed = true; }
        }
    }

    static class AirDrop
    {
        // USB IDs the candidate engine (WirDrop, MIT) drives. Listed here only to tell the user what was found.
        static readonly KeyValuePair<string, string>[] UsbAdapters =
        {
            new KeyValuePair<string, string>(@"USB\VID_2357&PID_012E\", "TP-Link Archer T3U Nano"),
            new KeyValuePair<string, string>(@"USB\VID_0BDA&PID_8912\", "ipTIME BE6500UA"),
        };

        public static readonly AirDropCoordinator Service = new AirDropCoordinator(Detect, NekoDrop.Instance, () => DateTime.UtcNow);

        // Only the exact card on the development laptop; other chips are listed in docs/airdrop-compatibility.md, unverified.
        const string Ax200 = @"PCI\VEN_8086&DEV_2723&";

        public static AirDropCapability Detect()
        {
            var ids = new List<string>(PresentIds("PCI"));
            ids.AddRange(PresentIds("USB"));
            return Describe(ids, NekoDrop.Installed);
        }

        internal static AirDropCapability Describe(IEnumerable<string> ids, bool engineInstalled)
        {
            var c = new AirDropCapability();
            foreach (string id in ids)
            {
                if (id.StartsWith(Ax200, StringComparison.OrdinalIgnoreCase)) c.BuiltIn = "Intel AX200";
                foreach (var a in UsbAdapters)
                    if (id.StartsWith(a.Key, StringComparison.OrdinalIgnoreCase)) c.Adapter = a.Value;
            }
            c.Reason = c.BuiltIn != null ? (engineInstalled ? "Installed, not yet verified on this PC" : "Driver setup needs your approval")
                : c.Adapter != null ? "AirDrop engine not installed yet" : "Needs a supported Wi-Fi card";
            c.Ready = c.BuiltIn != null && engineInstalled;
            return c;
        }
        const uint FilterEnumerator = 0x1, FilterPresent = 0x100;
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        static extern int CM_Get_Device_ID_List_SizeW(out uint length, string filter, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        static extern int CM_Get_Device_ID_ListW(string filter, [Out] char[] buffer, uint length, uint flags);

        // Present devices on one bus; read-only, no WMI.
        internal static string[] PresentIds(string bus)
        {
            uint n;
            if (CM_Get_Device_ID_List_SizeW(out n, bus, FilterEnumerator | FilterPresent) != 0 || n == 0) return new string[0];
            var buf = new char[n];
            if (CM_Get_Device_ID_ListW(bus, buf, n, FilterEnumerator | FilterPresent) != 0) return new string[0];
            return new string(buf).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
        }
    }
}
