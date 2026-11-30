// A tight, lossless PNG: 8-bit palette when the picture has 256 colours or fewer, else RGB or RGBA with
// per-row filters; no metadata.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace MacDock
{
    static class PngWriter
    {
        public static byte[] Encode(Bitmap b)
        {
            int w = b.Width, h = b.Height;
            var px = new int[w * h];
            BitmapData data = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            for (int y = 0; y < h; y++) Marshal.Copy(new IntPtr(data.Scan0.ToInt64() + (long)y * data.Stride), px, y * w, w);
            b.UnlockBits(data);

            var palette = new Dictionary<int, int>();
            bool alpha = false, indexed = true;
            foreach (int c in px)
            {
                if (((uint)c >> 24) != 255) alpha = true;
                if (indexed && !palette.ContainsKey(c)) { if (palette.Count == 256) indexed = false; else palette[c] = palette.Count; }
            }

            int bpp = indexed ? 1 : alpha ? 4 : 3, row = w * bpp;
            var raw = new MemoryStream((row + 1) * h);
            byte[] cur = new byte[row], prev = new byte[row], best = new byte[row], trial = new byte[row];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int c = px[y * w + x];
                    if (indexed) { cur[x] = (byte)palette[c]; continue; }
                    cur[x * bpp] = (byte)(c >> 16); cur[x * bpp + 1] = (byte)(c >> 8); cur[x * bpp + 2] = (byte)c;
                    if (alpha) cur[x * bpp + 3] = (byte)(c >> 24);
                }
                int filter = 0;
                if (indexed) Array.Copy(cur, best, row);
                else
                {
                    long score = long.MaxValue;
                    for (int f = 0; f < 5; f++)
                    {
                        long sum = 0;
                        for (int i = 0; i < row; i++)
                        {
                            int a = i >= bpp ? cur[i - bpp] : 0, up = prev[i], c = i >= bpp ? prev[i - bpp] : 0, sub = 0;
                            if (f == 1) sub = a; else if (f == 2) sub = up; else if (f == 3) sub = (a + up) / 2;
                            else if (f == 4) { int q = a + up - c, pa = Math.Abs(q - a), pb = Math.Abs(q - up), pc = Math.Abs(q - c); sub = pa <= pb && pa <= pc ? a : pb <= pc ? up : c; }
                            trial[i] = (byte)(cur[i] - sub);
                            sum += Math.Abs((int)(sbyte)trial[i]);
                        }
                        if (sum < score) { score = sum; filter = f; byte[] t = best; best = trial; trial = t; }
                    }
                }
                raw.WriteByte((byte)filter);
                raw.Write(best, 0, row);
                byte[] swap = prev; prev = cur; cur = swap;
            }

            var o = new MemoryStream();
            o.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, 0, 8);
            var head = new MemoryStream();
            Big(head, (uint)w); Big(head, (uint)h);
            head.Write(new byte[] { 8, (byte)(indexed ? 3 : alpha ? 6 : 2), 0, 0, 0 }, 0, 5);
            Chunk(o, "IHDR", head.ToArray());
            if (indexed)
            {
                var colours = new byte[palette.Count * 3];
                var clear = new byte[palette.Count];
                foreach (var kv in palette)
                {
                    colours[kv.Value * 3] = (byte)(kv.Key >> 16); colours[kv.Value * 3 + 1] = (byte)(kv.Key >> 8); colours[kv.Value * 3 + 2] = (byte)kv.Key;
                    clear[kv.Value] = (byte)(kv.Key >> 24);
                }
                Chunk(o, "PLTE", colours);
                if (alpha) Chunk(o, "tRNS", clear);
            }
            Chunk(o, "IDAT", Zlib.Pack(raw.ToArray()));
            Chunk(o, "IEND", new byte[0]);
            return o.ToArray();
        }

        static void Big(Stream o, uint v) { for (int s = 24; s >= 0; s -= 8) o.WriteByte((byte)(v >> s)); }

        static uint[] table;
        static void Chunk(Stream o, string type, byte[] data)
        {
            if (table == null)
            {
                var t = new uint[256];
                for (uint n = 0; n < 256; n++) { uint c = n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1; t[n] = c; }
                table = t;
            }
            byte[] name = Encoding.ASCII.GetBytes(type);
            Big(o, (uint)data.Length);
            o.Write(name, 0, 4); o.Write(data, 0, data.Length);
            uint crc = 0xFFFFFFFF;
            foreach (byte x in name) crc = table[(crc ^ x) & 255] ^ (crc >> 8);
            foreach (byte x in data) crc = table[(crc ^ x) & 255] ^ (crc >> 8);
            Big(o, crc ^ 0xFFFFFFFF);
        }
    }
}
