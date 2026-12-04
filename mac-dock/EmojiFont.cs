// Colour emoji from the bundled Noto Color Emoji font (SIL OFL 1.1, emoji\LICENSE-NotoColorEmoji.txt). GDI+ cannot draw
// colour fonts, so the PNG of each glyph is read straight from the font's CBDT table. Names and groups come from
// Unicode's emoji-test.txt. Draw() is how MacDock's own text shows the same emoji (switch: emoji-apple).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Text;

namespace MacDock
{
    sealed class EmojiItem
    {
        public string Text, Name;
        public int Group; // picker tab: 1 people, 2 nature, 3 food, 4 activity, 5 travel, 6 objects, 7 symbols, 8 flags
        public List<EmojiItem> Tones; // this one first, then its skin tone variants; null when it has none
    }

    static class EmojiFont
    {
        static readonly object gate = new object();

        // ---------- names ----------

        static List<EmojiItem> items;
        static Dictionary<string, EmojiItem> byText; // every fully qualified emoji, tones included
        static int longest;

        public static List<EmojiItem> Items { get { Load(); return items; } }
        public static EmojiItem Find(string text) { Load(); EmojiItem e; return byText.TryGetValue(text, out e) ? e : null; }

        static void Load()
        {
            lock (gate)
            {
                if (items != null) return;
                var list = new List<EmojiItem>();
                var all = new Dictionary<string, EmojiItem>(StringComparer.Ordinal);
                var bases = new Dictionary<string, EmojiItem>(StringComparer.Ordinal);
                try
                {
                    using (Stream s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("emoji.txt"))
                    using (var r = new StreamReader(s, Encoding.UTF8))
                    {
                        int group = 0;
                        string line;
                        while ((line = r.ReadLine()) != null)
                        {
                            if (line.StartsWith("# group: "))
                            {
                                string g = line.Substring(9);
                                group = g.StartsWith("Smileys") || g.StartsWith("People") ? 1 : g.StartsWith("Animals") ? 2 : g.StartsWith("Food") ? 3 : g.StartsWith("Activities") ? 4
                                    : g.StartsWith("Travel") ? 5 : g == "Objects" ? 6 : g == "Symbols" ? 7 : g == "Flags" ? 8 : 0;
                                continue;
                            }
                            int semi = line.IndexOf(';'), hash = line.IndexOf('#');
                            if (group == 0 || line.StartsWith("#") || semi < 0 || hash < semi || line.Substring(semi + 1, hash - semi - 1).Trim() != "fully-qualified") continue;
                            var text = new StringBuilder();
                            foreach (string hex in line.Substring(0, semi).Trim().Split(' ')) text.Append(char.ConvertFromUtf32(Convert.ToInt32(hex, 16)));
                            string[] tail = line.Substring(hash + 1).Trim().Split(new[] { ' ' }, 3); // emoji, version, name
                            if (tail.Length < 3) continue;
                            var item = new EmojiItem { Text = text.ToString(), Name = tail[2], Group = group };
                            all[item.Text] = item;
                            longest = Math.Max(longest, item.Text.Length);
                            // "waving hand: light skin tone" and "man: beard, dark skin tone" belong under their plain form.
                            int tone = item.Name.IndexOf("skin tone");
                            if (tone < 0) { list.Add(item); bases[item.Name] = item; continue; }
                            var kept = new List<string>();
                            int colon = item.Name.IndexOf(": ");
                            if (colon >= 0) foreach (string part in item.Name.Substring(colon + 2).Split(new[] { ", " }, StringSplitOptions.None)) if (!part.EndsWith("skin tone")) kept.Add(part);
                            string plain = colon < 0 ? item.Name : item.Name.Substring(0, colon) + (kept.Count > 0 ? ": " + string.Join(", ", kept.ToArray()) : "");
                            EmojiItem owner;
                            if (!bases.TryGetValue(plain, out owner)) continue;
                            if (owner.Tones == null) owner.Tones = new List<EmojiItem> { owner };
                            owner.Tones.Add(item);
                        }
                    }
                }
                catch (Exception e) { Program.Log("Emoji list: " + e.Message); }
                byText = all;
                items = list;
            }
        }

        // ---------- the font ----------

        static Stream font; // mapped from the exe image, never copied whole into memory
        static BinaryReader read;
        static Dictionary<int, int> cmap;
        static Dictionary<string, int> ligatures; // glyph ids as chars -> glyph
        static Dictionary<int, long[]> png; // glyph -> offset, length

        static int U8() { return read.ReadByte(); }
        static int U16() { int a = read.ReadByte(); return a << 8 | read.ReadByte(); }
        static long U32() { long a = U16(); return a << 16 | (uint)U16(); }
        static void Seek(long at) { font.Position = at; }

        static void Open()
        {
            if (png != null) return;
            cmap = new Dictionary<int, int>(); ligatures = new Dictionary<string, int>(StringComparer.Ordinal); png = new Dictionary<int, long[]>();
            try
            {
                font = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("emoji.ttf");
                read = new BinaryReader(font);
                var tables = new Dictionary<string, long>();
                Seek(4);
                int n = U16();
                for (int i = 0; i < n; i++)
                {
                    Seek(12 + i * 16);
                    string tag = Encoding.ASCII.GetString(read.ReadBytes(4));
                    U32();
                    tables[tag] = U32();
                }
                ReadCmap(tables["cmap"]);
                ReadLigatures(tables["GSUB"]);
                ReadBitmaps(tables["CBLC"], tables["CBDT"]);
            }
            catch (Exception e) { Program.Log("Emoji font: " + e.Message); }
        }

        static void ReadCmap(long at)
        {
            Seek(at + 2);
            int n = U16();
            for (int i = 0; i < n; i++)
            {
                Seek(at + 4 + i * 8 + 4);
                long sub = at + U32();
                Seek(sub);
                if (U16() != 12) continue;
                Seek(sub + 12);
                long groups = U32();
                for (long g = 0; g < groups; g++)
                {
                    long first = U32(), last = U32(), glyph = U32();
                    for (long c = first; c <= last; c++) cmap[(int)c] = (int)(glyph + c - first);
                }
                return;
            }
        }

        static void ReadLigatures(long at)
        {
            Seek(at + 8);
            long list = at + U16();
            Seek(list);
            int n = U16();
            for (int i = 0; i < n; i++)
            {
                Seek(list + 2 + i * 2);
                long lookup = list + U16();
                Seek(lookup);
                int type = U16(); U16();
                int subs = U16();
                for (int s = 0; s < subs; s++)
                {
                    Seek(lookup + 6 + s * 2);
                    long sub = lookup + U16();
                    int kind = type;
                    if (kind == 7) { Seek(sub + 2); kind = U16(); long far = U32(); sub += far; }
                    if (kind == 4) Ligature(sub);
                }
            }
        }

        static void Ligature(long sub)
        {
            Seek(sub + 2);
            long coverage = sub + U16();
            int sets = U16();
            var firsts = new List<int>();
            Seek(coverage);
            int format = U16(), count = U16();
            for (int i = 0; i < count; i++)
                if (format == 1) firsts.Add(U16());
                else { int a = U16(), b = U16(); U16(); for (int g = a; g <= b; g++) firsts.Add(g); }
            for (int i = 0; i < sets && i < firsts.Count; i++)
            {
                Seek(sub + 6 + i * 2);
                long set = sub + U16();
                Seek(set);
                int ligs = U16();
                for (int l = 0; l < ligs; l++)
                {
                    Seek(set + 2 + l * 2);
                    Seek(set + U16());
                    int glyph = U16(), parts = U16();
                    var key = new StringBuilder().Append((char)firsts[i]);
                    for (int p = 1; p < parts; p++) key.Append((char)U16());
                    ligatures[key.ToString()] = glyph;
                }
            }
        }

        static void ReadBitmaps(long loc, long dat)
        {
            Seek(loc + 4);
            long sizes = U32();
            for (long s = 0; s < sizes; s++)
            {
                Seek(loc + 8 + s * 48);
                long array = loc + U32();
                U32();
                long count = U32();
                for (long i = 0; i < count; i++)
                {
                    Seek(array + i * 8);
                    int first = U16(), last = U16();
                    long sub = array + U32();
                    Seek(sub);
                    int index = U16(), image = U16();
                    long data = dat + U32();
                    int head = image == 17 ? 5 : image == 18 ? 8 : image == 19 ? 0 : -1;
                    if (head < 0 || (index != 1 && index != 3)) continue;
                    var offsets = new long[last - first + 2];
                    for (int g = 0; g < offsets.Length; g++) offsets[g] = index == 1 ? U32() : U16();
                    for (int g = first; g <= last; g++)
                        if (offsets[g - first + 1] > offsets[g - first])
                            png[g] = new[] { data + offsets[g - first] + head + 4, offsets[g - first + 1] - offsets[g - first] - head - 4 };
                }
            }
        }

        static int Glyph(string text)
        {
            Open();
            for (int keep = 0; keep < 2; keep++) // the font's ligatures leave the "show as emoji" mark out
            {
                var key = new StringBuilder();
                for (int i = 0; i < text.Length; i++)
                {
                    int cp = char.ConvertToUtf32(text, i), g;
                    if (cp > 0xFFFF) i++;
                    if (cp == 0xFE0F && keep == 0) continue;
                    if (!cmap.TryGetValue(cp, out g)) return 0;
                    key.Append((char)g);
                }
                int found;
                if (key.Length == 1 && png.ContainsKey(key[0])) return key[0];
                if (ligatures.TryGetValue(key.ToString(), out found) && png.ContainsKey(found)) return found;
            }
            return 0;
        }

        static readonly Dictionary<string, Bitmap> cache = new Dictionary<string, Bitmap>(StringComparer.Ordinal);

        public static bool Has(string text) { lock (gate) return Glyph(text) != 0; }

        // The emoji as a bitmap px wide, or null. Cached: never dispose it.
        public static Bitmap Image(string text, int px)
        {
            px = Math.Max(8, Math.Min(136, px));
            lock (gate)
            {
                string key = px + text;
                Bitmap b;
                if (cache.TryGetValue(key, out b)) return b;
                int g = Glyph(text);
                if (g != 0)
                    try
                    {
                        Seek(png[g][0]);
                        using (var ms = new MemoryStream(read.ReadBytes((int)png[g][1])))
                        using (var full = new Bitmap(ms))
                        {
                            b = new Bitmap(px, px, PixelFormat.Format32bppPArgb);
                            using (Graphics gr = Graphics.FromImage(b))
                            {
                                gr.InterpolationMode = InterpolationMode.HighQualityBicubic;
                                gr.PixelOffsetMode = PixelOffsetMode.HighQuality;
                                float h = px * full.Height / (float)full.Width;
                                gr.DrawImage(full, 0, (px - h) / 2f, px, h);
                            }
                        }
                    }
                    catch (Exception e) { Program.Log("Emoji image: " + e.Message); b = null; }
                if (cache.Count > 900) cache.Clear(); // not disposed: one may still be on its way to the screen
                cache[key] = b;
                return b;
            }
        }

        // ---------- emoji inside MacDock's own text ----------

        static int appleState = -1;
        public static bool InText
        {
            get { if (appleState < 0) appleState = SetCfg.GetBool("emoji-apple", true) ? 1 : 0; return appleState == 1; }
            set { appleState = value ? 1 : 0; SetCfg.SetBool("emoji-apple", value); }
        }

        const char Gap = ' '; // an em space holds each emoji's place in the line

        static bool MayHold(string s)
        {
            if (s == null) return false;
            foreach (char c in s) if (c == '️' || (c >= '\uD83C' && c <= '\uD83E') || (c >= '⌚' && c <= '⭕')) return true;
            return false;
        }

        // s with each emoji replaced by a gap; found gets them in order. Plain symbols (no emoji form asked for) stay text.
        static string Cut(string s, List<string> found)
        {
            Load();
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length;)
            {
                int take = 0;
                char c = s[i];
                if (c >= '⌚' || (i + 1 < s.Length && s[i + 1] == '️'))
                    for (int n = Math.Min(longest, s.Length - i); n > 0; n--)
                        if (byText.ContainsKey(s.Substring(i, n))) { take = n; break; }
                if (take == 0) { sb.Append(c); i++; continue; }
                found.Add(s.Substring(i, take));
                sb.Append(Gap);
                i += take;
            }
            return sb.ToString();
        }

        // The text a font has to cover once the emoji are drawn as pictures.
        public static string Without(string s) { return InText && MayHold(s) ? Cut(s, new List<string>()) : s; }

        // Draws s in r with pictures for its emoji. False when there is nothing to replace: the caller draws it as usual.
        public static bool Draw(Graphics g, string s, Font f, Brush b, RectangleF r, StringFormat format)
        {
            if (f == null || !InText || !MayHold(s)) return false;
            var found = new List<string>();
            string text = Cut(s, found);
            if (found.Count == 0) return false;
            using (var sf = format == null ? new StringFormat() : (StringFormat)format.Clone())
            {
                sf.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
                g.DrawString(text, f, b, r, sf);
                var ranges = new List<CharacterRange>();
                var which = new List<string>();
                for (int i = 0, n = 0; i < text.Length && n < found.Count && ranges.Count < 32; i++)
                    if (text[i] == Gap) { ranges.Add(new CharacterRange(i, 1)); which.Add(found[n++]); }
                sf.SetMeasurableCharacterRanges(ranges.ToArray());
                Region[] places = g.MeasureCharacterRanges(text, f, r, sf);
                float em = f.SizeInPoints * g.DpiY / 72f;
                var solid = b as SolidBrush;
                using (var attr = new ImageAttributes())
                {
                    if (solid != null && solid.Color.A < 255) attr.SetColorMatrix(new ColorMatrix { Matrix33 = solid.Color.A / 255f });
                    float zoom = Math.Max(1f, Math.Abs(g.Transform.Elements[0]));
                    for (int i = 0; i < places.Length; i++)
                        using (places[i])
                        {
                            RectangleF at = places[i].GetBounds(g);
                            if (at.Width < 1) continue; // trimmed away
                            float side = em * 1.12f;
                            Bitmap picture = Image(which[i], (int)Math.Ceiling(side * zoom));
                            if (picture == null) continue;
                            var to = new Rectangle((int)Math.Round(at.X + (at.Width - side) / 2), (int)Math.Round(at.Y + (at.Height - side) / 2), (int)Math.Round(side), (int)Math.Round(side));
                            lock (picture) g.DrawImage(picture, to, 0, 0, picture.Width, picture.Height, GraphicsUnit.Pixel, attr);
                        }
                }
            }
            return true;
        }

        public static bool Draw(Graphics g, string s, Font f, Brush b, PointF p, StringFormat format)
        {
            if (f == null || !InText || !MayHold(s)) return false;
            using (var sf = format == null ? new StringFormat() : (StringFormat)format.Clone())
            {
                SizeF size = g.MeasureString(s, f, PointF.Empty, sf);
                float w = size.Width + f.Size * 4, h = size.Height;
                float x = sf.Alignment == StringAlignment.Center ? p.X - w / 2 : sf.Alignment == StringAlignment.Far ? p.X - w : p.X;
                float y = sf.LineAlignment == StringAlignment.Center ? p.Y - h / 2 : sf.LineAlignment == StringAlignment.Far ? p.Y - h : p.Y;
                sf.LineAlignment = StringAlignment.Near;
                sf.FormatFlags |= StringFormatFlags.NoClip;
                return Draw(g, s, f, b, new RectangleF(x, y, w, h * 1.5f), sf);
            }
        }
    }
}
