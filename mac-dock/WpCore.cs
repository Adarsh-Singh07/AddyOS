// Shared drawing kit of the MacDock wallpapers: colours, noise, and a pixel loop that spreads over the cores at low
// priority and finishes every pixel with film grain (which also hides banding).

using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Threading;
using System.Threading.Tasks;

namespace MacDock
{
    struct Col
    {
        public float R, G, B;
        public Col(float r, float g, float b) { R = r; G = g; B = b; }
        public Col(int hex) { R = ((hex >> 16) & 255) / 255f; G = ((hex >> 8) & 255) / 255f; B = (hex & 255) / 255f; }
        public static Col operator +(Col a, Col b) { return new Col(a.R + b.R, a.G + b.G, a.B + b.B); }
        public static Col operator *(Col a, float s) { return new Col(a.R * s, a.G * s, a.B * s); }
        public static Col operator *(Col a, Col b) { return new Col(a.R * b.R, a.G * b.G, a.B * b.B); }
        public static Col Mix(Col a, Col b, float t) { return new Col(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t); }
        // Adds light without clipping hard.
        public Col Screen(Col l, float s) { return new Col(1 - (1 - R) * (1 - l.R * s), 1 - (1 - G) * (1 - l.G * s), 1 - (1 - B) * (1 - l.B * s)); }
    }

    static class Wp
    {
        public static float Clamp(float v) { return v < 0 ? 0 : v > 1 ? 1 : v; }
        public static float Step(float a, float b, float v) { float t = Clamp((v - a) / (b - a)); return t * t * (3 - 2 * t); }
        public static float Lerp(float a, float b, float t) { return a + (b - a) * t; }
        public static float Exp(float v) { return (float)Math.Exp(v); }
        public static float Pow(float a, float b) { return (float)Math.Pow(a, b); }
        public static float Sin(float v) { return (float)Math.Sin(v); }
        public static float Cos(float v) { return (float)Math.Cos(v); }
        public static float Sqrt(float v) { return v <= 0 ? 0 : (float)Math.Sqrt(v); }
        public static float Frac(float v) { return v - (float)Math.Floor(v); }

        // A colour from stops spread evenly over 0..1.
        public static Col Ramp(float t, params int[] stops)
        {
            t = Clamp(t) * (stops.Length - 1);
            int i = Math.Min((int)t, stops.Length - 2);
            return Col.Mix(new Col(stops[i]), new Col(stops[i + 1]), t - i);
        }

        // ---- noise (0..1) ----

        public static float Hash(int x, int y)
        {
            unchecked
            {
                uint n = (uint)(x * 374761393 + y * 668265263);
                n = (n ^ (n >> 13)) * 1274126177u;
                return ((n ^ (n >> 16)) & 0xFFFFFF) / 16777215f;
            }
        }

        public static float Noise(float x, float y)
        {
            int ix = (int)x, iy = (int)y;
            if (x < ix) ix--;
            if (y < iy) iy--;
            float fx = x - ix, fy = y - iy;
            fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
            float a = Hash(ix, iy), b = Hash(ix + 1, iy), c = Hash(ix, iy + 1), d = Hash(ix + 1, iy + 1);
            return a + (b - a) * fx + (c - a) * fy + (a - b - c + d) * fx * fy;
        }

        public static float Noise3(float x, float y, float z)
        {
            int iz = (int)Math.Floor(z);
            float f = z - iz;
            f = f * f * (3 - 2 * f);
            return Lerp(Noise(x + iz * 37.17f, y + iz * 11.73f), Noise(x + (iz + 1) * 37.17f, y + (iz + 1) * 11.73f), f);
        }

        public static float Fbm(float x, float y, int octaves)
        {
            float sum = 0, amp = 0.5f, total = 0;
            for (int i = 0; i < octaves; i++)
            {
                sum += amp * Noise(x, y); total += amp; amp *= 0.5f;
                float nx = x * 1.6f - y * 1.2f + 17.3f; y = x * 1.2f + y * 1.6f + 9.1f; x = nx; // doubled and turned
            }
            return total == 0 ? 0.5f : sum / total;
        }

        public static float Fbm3(float x, float y, float z, int octaves)
        {
            float sum = 0, amp = 0.5f, total = 0;
            for (int i = 0; i < octaves; i++) { sum += amp * Noise3(x, y, z); total += amp; amp *= 0.5f; x = x * 2.03f + 5.2f; y = y * 2.03f + 1.3f; z = z * 2.03f + 8.7f; }
            return sum / total;
        }

        // Sharp crests, each octave weighted by the one before: mountains.
        public static float Ridged(float x, float y, int octaves)
        {
            float sum = 0, amp = 0.55f, weight = 1;
            for (int i = 0; i < octaves; i++)
            {
                float n = 1 - Math.Abs(Noise(x, y) * 2 - 1);
                n *= n * weight;
                weight = Clamp(n * 1.8f);
                sum += n * amp; amp *= 0.52f;
                float nx = x * 1.6f - y * 1.2f + 3.7f; y = x * 1.2f + y * 1.6f + 21.9f; x = nx;
            }
            return sum;
        }

        // ---- output ----

        public static void Rows(int count, Action<int> row)
        {
            var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 2) };
            Parallel.For(0, count, options, i =>
            {
                Thread t = Thread.CurrentThread;
                ThreadPriority was = t.Priority;
                t.Priority = ThreadPriority.BelowNormal; // the dock's animations come first
                try { row(i); }
                finally { t.Priority = was; }
            });
        }

        public static unsafe void Put(byte* p, Col c, int x, int y)
        {
            // Film grain, strongest in the mid tones.
            float n = Hash(x * 3 + 11, y * 7 + 5) + Hash(x + 101, y + 53) - 1;
            float l = Clamp(c.R * 0.3f + c.G * 0.6f + c.B * 0.1f);
            float g = n * (1.4f + 5.5f * l * (1 - l)) / 255f;
            p[0] = Byte(c.B + g); p[1] = Byte(c.G + g); p[2] = Byte(c.R + g);
        }

        static byte Byte(float v) { v = v * 255 + 0.5f; return v <= 0 ? (byte)0 : v >= 255 ? (byte)255 : (byte)v; }

        // u runs 0..w/h from the left, v 0..1 from the top; px is the size of one pixel in those units.
        public static unsafe Bitmap Shade(int w, int h, Func<float, float, Col> shader)
        {
            var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
            byte* origin = (byte*)data.Scan0;
            int stride = data.Stride;
            Rows(h, y =>
            {
                byte* row = origin + (long)y * stride;
                float v = (y + 0.5f) / h;
                for (int x = 0; x < w; x++) Put(row + x * 3, shader((x + 0.5f) / h, v), x, y);
            });
            bmp.UnlockBits(data);
            return bmp;
        }

        // A star field: one possible star per cell of a grid.
        public static float Stars(float u, float v, float cell, float density, float px)
        {
            float gx = u / cell, gy = v / cell;
            int ix = (int)Math.Floor(gx), iy = (int)Math.Floor(gy);
            float pick = Hash(ix + 71, iy + 13);
            if (pick > density) return 0;
            float dx = (gx - ix - 0.2f - 0.6f * Hash(ix, iy)) * cell, dy = (gy - iy - 0.2f - 0.6f * Hash(iy, ix + 5)) * cell;
            float size = px * (0.55f + 1.1f * Hash(ix + 3, iy + 9) * Hash(ix + 9, iy + 3));
            float d2 = (dx * dx + dy * dy) / (size * size);
            return d2 > 9 ? 0 : Exp(-d2) * (0.35f + 0.65f * pick / density);
        }
    }
}
