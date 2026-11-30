// "macOS Stills": original artwork in the manner of recent macOS default pictures (dawn cliffs, violet ribbons, a
// warm bloom, golden hills, a misty giant forest). Painted in layers, back to front, with light, haze and grain.

using System;
using System.Drawing;

namespace MacDock
{
    static class WpStill
    {
        static float Wide(float u, int w, int h) { return u + (1.7778f - w / (float)h) / 2; } // laid out for 16:9

        // One value per column, so that crest lines are computed once.
        static float[] Line(int w, Func<float, float> at, int pw, int ph)
        {
            var line = new float[w];
            for (int i = 0; i < w; i++) line[i] = at(Wide((i + 0.5f) / ph, pw, ph));
            return line;
        }

        // Cliffs stepping down into a calm sea while the sun comes up.
        public static Bitmap CoastDawn(int w, int h, bool dark)
        {
            const float Sea = 0.56f;
            float px = 1f / h;
            // base, height, left weight, roughness, seed
            float[][] layer =
            {
                new[] { 0.575f, 0.17f, 0.95f, 1.5f, 3.1f }, new[] { 0.63f, 0.22f, -0.85f, 1.3f, 8.4f }, new[] { 0.73f, 0.27f, 0.90f, 1.15f, 15.7f },
                new[] { 0.86f, 0.25f, -0.95f, 1.0f, 21.3f }, new[] { 1.01f, 0.30f, 0.80f, 0.9f, 33.9f }
            };
            var crest = new float[layer.Length][];
            for (int k = 0; k < layer.Length; k++)
            {
                float[] l = layer[k];
                crest[k] = Line(w, x =>
                {
                    float side = l[2] > 0 ? Wp.Step(1.55f, 0.0f, x) : Wp.Step(0.25f, 1.75f, x);
                    float rise = side * Math.Abs(l[2]);
                    float rough = Wp.Ridged(x * 2.4f * l[3] + l[4], l[4], 8) - 0.45f;
                    return l[0] - l[1] * Wp.Pow(rise, 0.75f) * (0.85f + 0.5f * Wp.Fbm(x * 3.1f + l[4], 2, 4)) - rough * 0.075f * (0.3f + rise);
                }, w, h);
            }
            int[] light = { 0xB48CC0, 0x8A5C9C, 0xC05C68, 0x70305C, 0x2C1440 }, night = { 0x2A3468, 0x1E2250, 0x3A1E50, 0x1C0E34, 0x08061A };
            int[] lit = { 0xFFC4B0, 0xFF9C88, 0xFF9450, 0xF06448, 0xA8385C }, moon = { 0x6878C0, 0x4C58A0, 0x7C50A0, 0x4C3478, 0x261C48 };
            return Wp.Shade(w, h, (u, v) =>
            {
                float x = Wide(u, w, h);
                int col = Math.Min(w - 1, (int)(u * h));
                float sx = 0.98f, sy = Sea - 0.055f, d = Wp.Sqrt((x - sx) * (x - sx) + (v - sy) * (v - sy) * 1.5f);
                Col c;
                if (v < Sea)
                {
                    c = dark ? Wp.Ramp(v / Sea, 0x050824, 0x141C54, 0x40347C, 0x8C5890) : Wp.Ramp(v / Sea, 0x4C68C0, 0x9C90D8, 0xF4A8B4, 0xFFD09C);
                    if (dark) c = c.Screen(new Col(1, 1, 1), Wp.Stars(x, v, 0.014f, 0.3f, px) * (1 - v / Sea));
                    float warp = Wp.Fbm(x * 2.2f, v * 7, 4);
                    float cloud = Wp.Step(0.50f, 0.80f, Wp.Fbm(x * 1.9f + warp * 1.4f, v * 12 + warp * 2.5f, 7)) * Wp.Step(0.03f, 0.2f, v);
                    Col cc = Col.Mix(dark ? new Col(0x4C3C80) : new Col(0xB080C0), dark ? new Col(0xD07098) : new Col(0xFFC0A0), Wp.Exp(-d * 1.8f));
                    c = Col.Mix(c, cc, cloud * 0.8f);
                    c = c.Screen(dark ? new Col(0xFF8C80) : new Col(0xFFE8B8), Wp.Exp(-d * 6.5f) * 0.85f);
                    c = Col.Mix(c, dark ? new Col(0xF0E4FF) : new Col(0xFFF8E4), Wp.Clamp((0.032f - Wp.Sqrt((x - sx) * (x - sx) + (v - sy) * (v - sy))) / px));
                }
                else
                {
                    float far = (v - Sea) / (1 - Sea);
                    c = dark ? Wp.Ramp(far, 0x6C4C84, 0x242458, 0x06081C) : Wp.Ramp(far, 0xF4B8AC, 0x8478BC, 0x28306C);
                    float swell = Wp.Noise(x * 14 + Wp.Fbm(x * 3, v * 9, 3) * 5, v * (260 - 190 * far));
                    c = c * (0.84f + 0.32f * swell);
                    float path = Wp.Exp(-Wp.Pow((x - sx) / (0.035f + far * 0.30f), 2));
                    float glint = Wp.Step(0.52f, 0.92f, Wp.Noise(x * (230 - 150 * far), v * (520 - 340 * far)));
                    c = c.Screen(dark ? new Col(0xFF94A0) : new Col(0xFFE4B0), path * (0.22f + glint * 0.75f) * (1 - far * 0.45f));
                }
                for (int k = 0; k < layer.Length; k++)
                {
                    float top = crest[k][col];
                    float shore = layer[k][0] + (Wp.Fbm(x * 8 + k * 7, 3, 5) - 0.5f) * 0.045f;
                    if (v < top - px || (k < 4 && v > shore + px)) continue;
                    float depth = v - top, t = k / 4f;
                    // Gullies run down the face; their sunward sides catch the light.
                    float run = (x - sx) * (1.0f + depth * 1.6f);
                    float g = Wp.Ridged(run * (11 - k) + layer[k][4] + Wp.Fbm(x * 7, v * 9, 4) * 1.6f, depth * 5.5f, 6);
                    float g2 = Wp.Ridged((run + 0.006f * Math.Sign(x - sx)) * (11 - k) + layer[k][4] + Wp.Fbm(x * 7, v * 9, 4) * 1.6f, depth * 5.5f, 6);
                    float face = Wp.Clamp((g2 - g) * 4.5f + 0.40f) * Wp.Exp(-depth * 3.2f);
                    Col rock = Col.Mix(new Col(dark ? night[k] : light[k]), new Col(dark ? moon[k] : lit[k]), face);
                    rock = rock * (0.86f + 0.28f * Wp.Fbm(x * 38, v * 52, 4)) * (1 - 0.34f * Wp.Step(0.03f, 0.3f, depth));
                    float scrub = Wp.Step(0.55f, 0.72f, Wp.Fbm(x * 16 + k, v * 22, 5)) * Wp.Step(0.02f, 0.09f, depth);
                    rock = Col.Mix(rock, new Col(dark ? night[Math.Min(4, k + 1)] : light[Math.Min(4, k + 1)]) * 0.75f, scrub * 0.65f);
                    rock = rock.Screen(new Col(dark ? 0xC080C0 : 0xFFE0B0), Wp.Exp(-Math.Max(0, depth) * 150) * (0.55f - t * 0.25f) * Wp.Exp(-Math.Abs(x - sx) * 0.8f));
                    if (k < 4)
                    {
                        float foot = Wp.Step(0.085f, 0.0f, shore - v);
                        float fog = foot * (0.35f + 0.8f * Wp.Fbm(x * 5 + k * 3, v * 17, 5));
                        rock = Col.Mix(rock, new Col(dark ? 0x7C5C98 : 0xFFD0C4), Wp.Clamp(fog * (0.85f - t * 0.4f)));
                    }
                    float haze = Wp.Pow(1 - t, 2) * 0.45f;
                    rock = Col.Mix(rock, new Col(dark ? 0x54447C : 0xF4B4B4), haze);
                    float edgeOn = k < 4 ? Wp.Clamp((shore - v) / px + 0.5f) : 1;
                    c = Col.Mix(c, rock, Wp.Clamp(depth / px + 0.5f) * edgeOn);
                }
                return c;
            });
        }

        // Broad sheets of colour sweeping up across the picture, each rolling from shadow to a bright lip.
        public static Bitmap VioletRibbons(int w, int h, bool dark)
        {
            // height at the left, climb, swing, frequency, phase
            float[][] sheet =
            {
                new[] { 0.30f, -0.34f, 0.11f, 2.3f, 0.6f }, new[] { 0.52f, -0.45f, 0.14f, 2.0f, 2.2f }, new[] { 0.74f, -0.50f, 0.13f, 2.5f, 3.9f },
                new[] { 0.93f, -0.46f, 0.15f, 2.2f, 5.4f }, new[] { 1.10f, -0.36f, 0.12f, 2.8f, 1.1f }, new[] { 1.27f, -0.30f, 0.10f, 2.4f, 4.6f }
            };
            // deep side, bright lip
            int[] light = { 0x9C8CF0, 0xE4DCFF, 0x6C54D8, 0xF0B8F4, 0x4430B8, 0xB08CFF, 0x2848C8, 0x7CC8FF, 0x5C18A0, 0xF47CD0, 0x1C1878, 0x5C84F0 };
            int[] night = { 0x241460, 0x7C60D0, 0x1C0850, 0xB04CC0, 0x0C0640, 0x6038D0, 0x040C48, 0x2478D8, 0x200340, 0xC02C98, 0x03021C, 0x2C40A8 };
            int[] tone = dark ? night : light;
            float px = 1.4f / h;
            var edge = new float[sheet.Length][];
            for (int k = 0; k < sheet.Length; k++)
            {
                float[] s = sheet[k];
                edge[k] = Line(w, x => s[0] + s[1] * Wp.Step(-0.2f, 2.0f, x) + s[2] * Wp.Sin(x * s[3] + s[4]) + s[2] * 0.28f * Wp.Sin(x * s[3] * 2.3f + s[4] * 2), w, h);
            }
            return Wp.Shade(w, h, (u, v) =>
            {
                float x = Wide(u, w, h);
                int col = Math.Min(w - 1, (int)(u * h));
                Col c = dark ? Wp.Ramp(v + (x - 0.9f) * 0.2f, 0x05031C, 0x180C48, 0x080624) : Wp.Ramp(v + (x - 0.9f) * 0.2f, 0xD8D0FF, 0xF4E4FF, 0xC4D8FF);
                for (int k = 0; k < sheet.Length; k++)
                {
                    float d = v - edge[k][col];
                    if (d < -px)
                    {
                        if (d > -0.10f) c = c * (1 - (dark ? 0.50f : 0.24f) * Wp.Pow(1 + d / 0.10f, 2.2f));
                        continue;
                    }
                    float thick = 0.17f + 0.08f * Wp.Sin(x * 3.1f + k * 1.9f);
                    float t = Wp.Clamp(d / thick);
                    Col lip = new Col(tone[k * 2 + 1]), deep = new Col(tone[k * 2]);
                    Col body = Col.Mix(lip, deep, Wp.Step(0.0f, 0.85f, t + 0.16f * Wp.Sin(x * 2.2f + k * 2.7f)));
                    // A second soft fold inside the sheet, and the colour drifting along it.
                    float fold = Wp.Exp(-Wp.Pow((t - 0.52f - 0.2f * Wp.Sin(x * 1.7f + k)) * 6.5f, 2));
                    body = body.Screen(lip, fold * 0.30f);
                    body = Col.Mix(body, new Col(tone[(k * 2 + 3) % 12]), 0.32f * Wp.Step(0.7f, 1.8f, x + 0.3f * Wp.Sin(k * 2.1f)));
                    float streak = Wp.Noise(x * 1.4f + k, d * 90 + Wp.Sin(x * 4) * 2) - 0.5f;
                    body = body * (1 + streak * 0.07f);
                    body = body.Screen(new Col(1, 1, 1), Wp.Exp(-Math.Max(0, d) * 190) * (dark ? 0.30f : 0.62f) + Wp.Exp(-Math.Max(0, d) * 32) * (dark ? 0.07f : 0.16f));
                    c = Col.Mix(c, body, Wp.Clamp((d + px) / (2 * px)));
                }
                float vx = x / 1.7778f - 0.5f, vy = v - 0.5f;
                return c * (1 - (dark ? 0.5f : 0.12f) * Wp.Pow(vx * vx + vy * vy, 1.1f));
            });
        }

        // An abstract flower of long glowing petals fanning up from below the frame.
        public static Bitmap WarmBloom(int w, int h, bool dark)
        {
            // direction (radians, 0 is right, upward negative), length, half width, bend, root colour, tip colour
            float[][] petal =
            {
                new[] { -2.80f, 1.15f, 0.27f, 0.30f, 0 }, new[] { -0.20f, 1.10f, 0.28f, -0.32f, 1 }, new[] { -2.52f, 1.20f, 0.25f, 0.42f, 2 }, new[] { -0.62f, 1.24f, 0.26f, -0.38f, 3 },
                new[] { -2.02f, 1.16f, 0.24f, 0.36f, 1 }, new[] { -1.08f, 1.18f, 0.25f, -0.30f, 0 }, new[] { -1.55f, 1.05f, 0.23f, 0.22f, 3 },
                new[] { -2.72f, 0.74f, 0.20f, 0.52f, 3 }, new[] { -0.40f, 0.76f, 0.20f, -0.55f, 2 }, new[] { -2.16f, 0.78f, 0.19f, 0.46f, 0 }, new[] { -0.95f, 0.74f, 0.19f, -0.46f, 1 },
                new[] { -1.76f, 0.62f, 0.16f, 0.30f, 2 }, new[] { -1.28f, 0.52f, 0.14f, -0.34f, 0 }
            };
            int[] light = { 0xE8481C, 0xFFB45C, 0xD02470, 0xFF9490, 0x6C28C0, 0xD48CFF, 0xF06A10, 0xFFE084 };
            int[] night = { 0x8C1404, 0xFF7C1C, 0x6C0444, 0xF0346C, 0x240468, 0x8C3CF0, 0x902C00, 0xFFB020 };
            int[] tone = dark ? night : light;
            float px = 1.4f / h;
            return Wp.Shade(w, h, (u, v) =>
            {
                float x = Wide(u, w, h);
                float ox = x - 0.89f, oy = v - 1.10f, r = Wp.Sqrt(ox * ox + oy * oy), angle = (float)Math.Atan2(oy, ox);
                Col c = dark ? Wp.Ramp(v, 0x03041C, 0x0C0C44, 0x281058) : Wp.Ramp(v, 0x7C8CE8, 0xC4B0F4, 0xFFD0C4);
                c = c.Screen(new Col(dark ? 0x8C1C70 : 0xFFE8C0), Wp.Exp(-r * r * 1.5f) * 0.75f);
                for (int k = 0; k < petal.Length; k++)
                {
                    float[] p = petal[k];
                    float along = r / p[1];
                    if (along > 1.04f) continue;
                    float aim = p[0] + p[3] * (along - 0.45f) + 0.06f * Wp.Sin(along * 5 + k);
                    float off = angle - aim;
                    if (off > 3.14159f) off -= 6.28318f; else if (off < -3.14159f) off += 6.28318f;
                    // Narrow at the root, full in the middle, rounded to the tip.
                    float half = p[2] * Wp.Pow(Wp.Clamp(1 - Wp.Pow(Math.Abs(along * 1.7f - 1.0f) / (along * 1.7f > 1 ? 0.72f : 1.05f), 2.4f)), 0.7f);
                    float across = off * r, wide = half * 0.9f * (0.35f + 0.65f * Wp.Clamp(r * 1.6f));
                    float inside = wide - Math.Abs(across);
                    if (inside < -px || along > 1)
                    {
                        if (inside > -0.075f && along <= 1) c = c * (1 - (dark ? 0.40f : 0.17f) * Wp.Pow(1 + Math.Min(0, inside) / 0.075f, 2) * Wp.Step(1.0f, 0.82f, along));
                        continue;
                    }
                    int pick = (int)p[4];
                    float side = across / Math.Max(0.002f, wide) * Math.Sign(p[3]);
                    Col body = Col.Mix(new Col(tone[pick * 2]), new Col(tone[pick * 2 + 1]), Wp.Step(0.1f, 1.0f, along + side * 0.18f));
                    // One half curls toward the light, the other falls into shade; fine veins follow the petal.
                    body = body * (0.74f + 0.34f * Wp.Step(-0.9f, 0.9f, -side)) * (0.55f + 0.45f * Wp.Step(0.05f, 0.7f, along));
                    float vein = Wp.Noise(side * 13 + k * 7, along * 2.4f) - 0.5f;
                    body = body * (1 + vein * 0.13f);
                    float spine = Wp.Exp(-Wp.Pow((side + 0.08f) * 7, 2)) * Wp.Step(1.0f, 0.4f, along);
                    body = body.Screen(new Col(tone[pick * 2 + 1]), spine * 0.30f);
                    float rim = Wp.Exp(-Math.Max(0, inside) * 75);
                    body = body.Screen(new Col(tone[pick * 2 + 1]), rim * 0.55f).Screen(new Col(1, 1, 1), rim * rim * (dark ? 0.22f : 0.45f));
                    float cover = Wp.Clamp((inside + px) / (2 * px)) * (0.93f + 0.07f * Wp.Step(0.9f, 0.3f, along));
                    c = Col.Mix(c, body, cover);
                }
                return c.Screen(new Col(0xFFC050), Wp.Exp(-r * r * 22) * 0.85f);
            });
        }

        // Rolling hills of ripe grass and vine rows under a wide sky, oaks along the ridges.
        public static Bitmap GoldenHills(int w, int h, bool dark)
        {
            float px = 1f / h;
            // base, swell, frequency, seed
            float[][] hill = { new[] { 0.47f, 0.07f, 1.5f, 2.2f }, new[] { 0.55f, 0.11f, 1.2f, 7.5f }, new[] { 0.66f, 0.13f, 1.0f, 12.1f }, new[] { 0.80f, 0.15f, 0.85f, 19.4f }, new[] { 0.99f, 0.17f, 0.75f, 27.8f } };
            var crest = new float[hill.Length][];
            for (int k = 0; k < hill.Length; k++)
            {
                float[] l = hill[k];
                crest[k] = Line(w, x => l[0] - l[1] * ((Wp.Fbm(x * l[2] * 1.5f + l[3], l[3], 3) - 0.5f) * 2.4f + 0.35f * Wp.Sin(x * l[2] * 3 + l[3])), w, h);
            }
            return Wp.Shade(w, h, (u, v) =>
            {
                float x = Wide(u, w, h);
                int col = Math.Min(w - 1, (int)(u * h));
                float sx = 0.34f, sy = 0.27f, d = Wp.Sqrt((x - sx) * (x - sx) + (v - sy) * (v - sy));
                Col c = dark ? Wp.Ramp(v / 0.55f, 0x040A24, 0x142458, 0x3C4478, 0x8C607C) : Wp.Ramp(v / 0.55f, 0x4C8CD4, 0x94C4EC, 0xF4E4C4, 0xFFD494);
                if (dark) c = c.Screen(new Col(1, 1, 1), Wp.Stars(x, v, 0.013f, 0.3f, px) * Wp.Step(0.45f, 0.05f, v));
                float warp = Wp.Fbm(x * 1.6f, v * 4, 4);
                float cloud = Wp.Step(0.52f, 0.82f, Wp.Fbm(x * 1.7f + warp * 1.8f, v * 6.5f + warp * 2, 7));
                c = Col.Mix(c, dark ? new Col(0x4C4C80) : new Col(0xFFF4E4), cloud * 0.75f * Wp.Step(0.50f, 0.25f, v));
                c = c.Screen(new Col(dark ? 0xB8C8FF : 0xFFE8A8), Wp.Exp(-d * 4.5f) * 0.65f + Wp.Clamp((0.030f - d) / px) * 0.9f);
                for (int k = 0; k < hill.Length; k++)
                {
                    float top = crest[k][col], t = k / 4f;
                    // Oaks standing on the ridge line.
                    float cell = 0.05f + 0.012f * k;
                    int id = (int)Math.Floor(x / cell);
                    float tree = 0, shadeOf = 0;
                    for (int n = id - 1; n <= id + 1; n++)
                    {
                        if (Wp.Hash(n, k * 13 + 1) > 0.16f + 0.2f * Wp.Step(0.5f, 0.7f, Wp.Noise(n * 0.3f, k))) continue;
                        float tx = (n + 0.2f + 0.6f * Wp.Hash(n, k)) * cell, size = (0.008f + 0.010f * k) * (0.6f + 0.8f * Wp.Hash(n + 3, k));
                        int at = Math.Max(0, Math.Min(w - 1, (int)((tx - (1.7778f - w / (float)h) / 2) * h)));
                        float ty = crest[k][at] + size * (Wp.Hash(k, n) * 1.3f - 0.45f);
                        float dx = (x - tx) / (size * 1.25f), dy = (v - ty) / size;
                        float leaf = Wp.Fbm(x * 190 / (1 + k * 0.3f), v * 190 / (1 + k * 0.3f), 3);
                        float cov = Wp.Clamp((1 - Wp.Sqrt(dx * dx + dy * dy) + (leaf - 0.5f) * 1.1f) * size / px * 0.8f);
                        if (cov > tree) { tree = cov; shadeOf = Wp.Clamp(0.55f - (dx * 0.5f + dy * 0.7f)) + (leaf - 0.5f) * 0.8f; }
                    }
                    float depth = v - top;
                    if (depth >= -px)
                    {
                        float slope = (crest[k][Math.Min(w - 1, col + h / 90 + 1)] - crest[k][Math.Max(0, col - h / 90 - 1)]) * 22;
                        float roll = Wp.Fbm(x * 3.3f + k * 5, depth * 9 - x, 4);
                        float sun = Wp.Clamp(0.55f + slope * 0.35f + (roll - 0.5f) * 1.7f - depth * 0.9f);
                        Col field = dark ? Wp.Ramp(sun, 0x080C18, 0x1C2030, 0x4C4438, 0x8C7850)
                                         : k % 2 == 1 ? Wp.Ramp(sun, 0x4C4818, 0x9C8420, 0xE8B838, 0xFFE484) : Wp.Ramp(sun, 0x38501C, 0x7C8828, 0xCCA834, 0xFFD870);
                        // Vine rows converge toward the distance.
                        float vine = Wp.Step(0.45f, 0.62f, Wp.Fbm(x * 2.1f + k * 9, depth * 4, 3));
                        float lane = (x - 0.9f - k * 0.17f) / (depth + 0.045f + k * 0.012f);
                        float row = Wp.Sin(lane * (15 - k) + Wp.Fbm(x * 5, v * 5, 3) * 2.5f);
                        field = field * (1 - vine * 0.34f * Wp.Step(0.1f, 0.85f, row) * Wp.Step(0.004f, 0.03f, depth));
                        float blade = Wp.Noise(x * (330 - k * 45), v * (120 - k * 16) + x * 40) - 0.5f;
                        field = field * (1 + blade * (0.08f + 0.05f * k)) * (0.90f + 0.2f * Wp.Fbm(x * 26, v * 40, 4));
                        field = field.Screen(new Col(dark ? 0x8C9CE0 : 0xFFF0B0), Wp.Exp(-Math.Max(0, depth) * 120) * 0.45f);
                        field = Col.Mix(field, new Col(dark ? 0x54547C : 0xE8D8C4), Wp.Pow(1 - t, 1.8f) * 0.60f);
                        field = Col.Mix(field, new Col(dark ? 0x484C78 : 0xF4E4C8), Wp.Step(0.10f, 0.0f, (k < 4 ? crest[k + 1][col] : 2) - v) * (0.38f - t * 0.3f));
                        c = Col.Mix(c, field, Wp.Clamp(depth / px + 0.5f));
                    }
                    if (tree > 0)
                    {
                        Col leafy = dark ? Wp.Ramp(shadeOf, 0x03060C, 0x101C28, 0x2C3C40) : Wp.Ramp(shadeOf, 0x14240C, 0x364C18, 0x8C8C2C);
                        leafy = Col.Mix(leafy, new Col(dark ? 0x54547C : 0xDCD0C0), Wp.Pow(1 - t, 1.8f) * 0.55f);
                        c = Col.Mix(c, leafy, tree);
                    }
                }
                return c;
            });
        }

        // Giant trunks in morning mist, shafts of light between them, ferns on the forest floor.
        public static Bitmap Redwoods(int w, int h, bool dark)
        {
            float px = 1f / h;
            // trunks per unit width, half width, distance haze, seed
            float[][] stand = { new[] { 17f, 0.007f, 0.86f, 5 }, new[] { 10f, 0.014f, 0.68f, 17 }, new[] { 6f, 0.027f, 0.46f, 29 }, new[] { 3.2f, 0.050f, 0.22f, 43 }, new[] { 1.45f, 0.115f, 0.0f, 61 } };
            return Wp.Shade(w, h, (u, v) =>
            {
                float x = Wide(u, w, h);
                float lx = 1.12f, ly = -0.15f, d = Wp.Sqrt((x - lx) * (x - lx) * 1.4f + (v - ly) * (v - ly) * 0.7f);
                Col mist = dark ? Col.Mix(new Col(0x1C3450), new Col(0x7C9CC4), Wp.Exp(-d * 1.7f)) : Col.Mix(new Col(0x8CB4A4), new Col(0xFFF0C4), Wp.Exp(-d * 1.5f));
                Col c = mist * (1.02f - 0.2f * Wp.Step(0.55f, 1.0f, v));
                for (int k = 0; k < stand.Length; k++)
                {
                    float[] s = stand[k];
                    float gx = x * s[0] + s[3] * 0.37f;
                    int id = (int)Math.Floor(gx);
                    float cover = 0, across = 0, centre = 0;
                    for (int n = id - 1; n <= id + 1; n++)
                    {
                        if (Wp.Hash(n, (int)s[3]) < (k == 4 ? 0.30f : 0.16f)) continue;
                        float tx = (n + 0.2f + 0.6f * Wp.Hash(n, (int)s[3] + 1) - s[3] * 0.37f) / s[0];
                        // The very front keeps the middle of the picture open.
                        if (k == 4 && Math.Abs(tx - 0.98f) < 0.36f) continue;
                        float lean = (Wp.Hash(n, (int)s[3] + 2) - 0.5f) * 0.045f * (v - 0.5f);
                        float floor = 0.72f + k * 0.075f;
                        float flare = 1 + 0.75f * Wp.Pow(Wp.Clamp((v - floor + 0.2f) / 0.24f), 2.4f) + 0.16f * (1 - v);
                        float half = s[1] * (0.55f + 0.75f * Wp.Hash(n, (int)s[3] + 3)) * flare + (Wp.Noise(v * 13 + n, k) - 0.5f) * s[1] * 0.22f;
                        float off = x - tx - lean;
                        float cov = Wp.Clamp((half - Math.Abs(off)) / px + 0.5f) * Wp.Clamp((floor + 0.04f + 0.015f * Wp.Noise(x * 60, n) - v) / (px * 4));
                        if (cov > cover) { cover = cov; across = off / half; centre = tx; }
                    }
                    if (cover > 0)
                    {
                        // Deeply furrowed bark, rounded by the light from one side.
                        float turn = (float)Math.Asin(Math.Max(-0.999f, Math.Min(0.999f, across)));
                        float grain = turn * (5.5f + k * 1.2f) + centre * 31 + Wp.Fbm(turn * 2.5f + centre * 9, v * 5.5f, 4) * 3.2f;
                        float furrow = Wp.Ridged(grain, v * (3.2f + k * 0.4f) + centre * 7, 6);
                        float fine = Wp.Fbm(grain * 5, v * 38, 4);
                        float round = Wp.Clamp(0.45f + across * Math.Sign(lx - centre) * 0.62f - across * across * 0.18f);
                        Col bark = dark ? Wp.Ramp(furrow * 0.9f + fine * 0.5f - 0.2f, 0x030508, 0x161420, 0x30283C, 0x4C4458)
                                        : Wp.Ramp(furrow * 0.9f + fine * 0.5f - 0.2f, 0x180806, 0x4C2012, 0x8C4422, 0xC0764C);
                        bark = bark * (0.38f + 0.95f * round);
                        bark = bark.Screen(new Col(dark ? 0x7CA0D0 : 0xFFD890), Wp.Pow(Wp.Clamp(across * Math.Sign(lx - centre)), 5) * 0.55f * (0.5f + furrow));
                        float moss = Wp.Step(0.56f, 0.76f, Wp.Fbm(x * 21, v * 12 + centre * 5, 5)) * Wp.Step(0.35f, 0.9f, v);
                        bark = Col.Mix(bark, dark ? new Col(0x14282C) : new Col(0x5C7420) * (0.6f + round * 0.7f), moss * 0.7f);
                        c = Col.Mix(c, Col.Mix(bark, mist, s[2]), cover);
                    }
                    // Boughs hanging across the top.
                    float spray = Wp.Fbm(x * (13 - k * 1.7f) + s[3] + Wp.Fbm(x * 5, v * 5, 3) * 2, v * (23 - k * 3), 5);
                    float hang = 0.10f + 0.34f * Wp.Pow(Wp.Fbm(x * (3.4f - k * 0.4f) + s[3], 1.5f, 4), 1.6f) - (k == 4 ? 0.05f : 0);
                    float needles = Wp.Step(0.47f, 0.60f, spray + (hang - v) * 1.35f - 0.04f) * Wp.Step(hang + 0.12f, hang - 0.05f, v);
                    if (needles > 0)
                    {
                        float tip = Wp.Clamp((Wp.Fbm(x * (120 - k * 14) + v * 40, v * (150 - k * 17), 4) - 0.5f) * 1.9f + 0.5f);
                        Col green = dark ? Wp.Ramp(tip, 0x02080A, 0x0C2024, 0x1C3C40) : Wp.Ramp(tip, 0x0C240C, 0x24501C, 0x7C9C34);
                        c = Col.Mix(c, Col.Mix(green, mist, s[2] * 0.92f), needles);
                    }
                    // Ground and ferns in front of this stand.
                    float soil = 0.755f + k * 0.073f - (Wp.Fbm(x * (4 - k * 0.5f) + s[3], 7, 4) - 0.5f) * 0.09f;
                    float frond = Wp.Pow(Math.Abs(Wp.Sin(x * (95 - k * 13) + Wp.Noise(x * 9, v * 30) * 7)), 3) * (0.012f + 0.014f * k) * Wp.Noise(x * (28 - k * 3), k * 3);
                    if (v > soil - frond - px)
                    {
                        float leaf = Wp.Fbm(x * (70 - k * 9) + v * 25, v * (95 - k * 11), 4);
                        float blade = Wp.Ridged(x * (34 - k * 4) + Wp.Sin(v * 40) * 0.6f, v * (52 - k * 6) - x * 9, 4);
                        float glow = Wp.Clamp(leaf * 0.8f + blade * 0.7f - 0.35f - (v - soil) * 1.6f);
                        Col fern = dark ? Wp.Ramp(glow, 0x010406, 0x081A1C, 0x1C4044, 0x4C7C80) : Wp.Ramp(glow, 0x081404, 0x1C3C0C, 0x4C7C1C, 0xC0D45C);
                        c = Col.Mix(c, Col.Mix(fern, mist, s[2] * 0.85f), Wp.Clamp((v - soil + frond) / px + 0.5f));
                    }
                    // A band of mist after each stand.
                    if (k < 4) c = Col.Mix(c, mist, Wp.Exp(-Wp.Pow((v - 0.70f - k * 0.075f) * 9, 2)) * (0.52f - k * 0.09f) * (0.5f + Wp.Fbm(x * 3.5f + k * 6, v * 9, 4)));
                    // Light falling between this stand and the next.
                    if (k == 2 || k == 3)
                    {
                        float angle = (float)Math.Atan2(v - ly, x - lx);
                        float ray = Wp.Step(0.46f, 0.84f, Wp.Noise(angle * 15 + k * 4, 1.3f) * 0.65f + Wp.Noise(angle * 43, k) * 0.35f);
                        c = c.Screen(new Col(dark ? 0x8CB4E8 : 0xFFECAC), ray * Wp.Exp(-d * 0.9f) * (k == 2 ? 0.42f : 0.26f) * Wp.Step(1.05f, 0.35f, v));
                    }
                }
                if (dark)
                {
                    // Fireflies.
                    float fly = Wp.Stars(x + 4.2f, v, 0.07f, 0.28f, px * 2.4f) * Wp.Step(0.45f, 0.75f, v);
                    c = c.Screen(new Col(0xD8FF8C), fly);
                }
                float vx = x / 1.7778f - 0.5f, vy = v - 0.5f;
                return c * (1 - 0.5f * Wp.Pow(vx * vx + vy * vy, 1.2f));
            });
        }
    }
}
