using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace MacDock
{
    sealed class AirDropMessage
    {
        public int v { get; set; }                              // protocol version
        public string id { get; set; }                          // correlation id
        public string type { get; set; }                        // request or event name
        public Dictionary<string, object> body { get; set; }
    }

    // Wire format between MacDock and the AirDrop helper: 4-byte little-endian length, then that many bytes of UTF-8 JSON.
    static class AirDropPipe
    {
        public const int Version = 1;
        public const int MaxFrame = 64 * 1024;

        static readonly HashSet<string> Types = new HashSet<string>(StringComparer.Ordinal)
        {
            "hello", "get_capabilities", "set_receive_mode", "start_discovery", "stop_discovery", "send", "accept", "decline", "cancel", "get_state", "shutdown",
            "capabilities_changed", "receive_mode_changed", "peer_found", "peer_updated", "peer_lost", "incoming_request",
            "transfer_started", "transfer_progress", "transfer_completed", "transfer_failed", "transfer_cancelled", "radio_restore_status",
        };

        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        public static void Write(Stream s, AirDropMessage m)
        {
            Check(m);
            byte[] json = Utf8.GetBytes(new JavaScriptSerializer { MaxJsonLength = MaxFrame }.Serialize(m));
            if (json.Length > MaxFrame) throw new InvalidDataException("frame too large");
            var frame = new byte[4 + json.Length];
            for (int i = 0; i < 4; i++) frame[i] = (byte)(json.Length >> (8 * i));
            Buffer.BlockCopy(json, 0, frame, 4, json.Length);
            s.Write(frame, 0, frame.Length);
            s.Flush();
        }

        // Null when the other side closed cleanly between frames; InvalidDataException for anything malformed.
        public static AirDropMessage Read(Stream s)
        {
            var head = new byte[4];
            if (!Fill(s, head, true)) return null;
            int n = head[0] | head[1] << 8 | head[2] << 16 | head[3] << 24;
            if (n <= 0 || n > MaxFrame) throw new InvalidDataException("bad frame length");
            var json = new byte[n];
            Fill(s, json, false);
            AirDropMessage m;
            try { m = new JavaScriptSerializer { MaxJsonLength = MaxFrame, RecursionLimit = 16 }.Deserialize<AirDropMessage>(Utf8.GetString(json)); }
            catch (Exception ex) { throw new InvalidDataException("bad frame", ex); }
            Check(m);
            return m;
        }

        static void Check(AirDropMessage m)
        {
            if (m == null || m.v != Version) throw new InvalidDataException("wrong protocol version");
            if (string.IsNullOrEmpty(m.id) || m.type == null || !Types.Contains(m.type)) throw new InvalidDataException("unknown message");
        }

        static bool Fill(Stream s, byte[] buf, bool endOk)
        {
            int got = 0;
            while (got < buf.Length)
            {
                int r = s.Read(buf, got, buf.Length - got);
                if (r <= 0)
                {
                    if (got == 0 && endOk) return false;
                    throw new InvalidDataException("truncated frame");
                }
                got += r;
            }
            return true;
        }
    }
}
