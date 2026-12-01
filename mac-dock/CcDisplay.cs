// Control Center's Display card expanded in place (see CcMedia.cs for the shared grow animation): a brightness slider per
// screen, round Dark Mode and Night Light switches, the Night Light warmth and a button to Windows' display settings.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class GlassPanel
    {
        sealed class DisplayBar
        {
            public Rectangle Hit;           // window pixels; Track is inside it
            public Rectangle Track;
            public Action<double> Set;
            public double Value;            // level when drawn
            public bool Brightness;         // a screen's brightness bar
        }

        static bool IsDisplayCard(PanelRow r) { return r.Card && r.Sun; }

        int DisplayHeight(int screens, bool warmth) { return Sx(52) + screens * Sx(60) + Sx(100) + (warmth ? Sx(60) : 0) + Sx(54); }

        // Reads the switches into the view. A switch just pressed keeps its new value while Windows is still applying it.
        void DisplayRead()
        {
            MediaView v = media;
            bool waiting = unchecked(Environment.TickCount - v.SwitchedAt) < 3500;
            if (!waiting) { v.Dark = DarkMode.IsOn(); v.Night = NightLight.IsOn(); }
            v.Warmth = NightLight.Strength();
        }

        // Keeps the small tile behind the panel in step with a switch pressed here.
        void DisplayMirror(string id, bool on)
        {
            foreach (PanelRow r in rows)
                if (r.Key == id + "#0") { r.Active = on; r.Anim = on ? 1 : 0; r.Sub = on ? "On" : "Off"; }
        }

        void ToggleDark()
        {
            MediaView v = media;
            bool want = !v.Dark;
            v.Dark = want; v.SwitchedAt = Environment.TickCount;
            DisplayMirror("dark", want);
            Task.Run(() => DarkMode.Set(want));
        }

        void ToggleNight()
        {
            MediaView v = media;
            if (v.Night == null) { BeginClose(); Panels.OpenNightLightSettings(); return; }
            bool want = !v.Night.Value;
            v.Night = want; v.SwitchedAt = Environment.TickCount;
            DisplayMirror("nightlight", want);
            Task.Run(() => NightLight.Set(want));
        }

        void DrawDisplay(Graphics g, Color fg, Color dim)
        {
            MediaView v = media;
            Rectangle f = v.Full;
            int left = f.Left + Sx(24), w = f.Width - Sx(48), y = f.Top + Sx(52);
            v.Bars.Clear();
            foreach (PanelRow screen in v.Screens)
            {
                PanelRow row = screen;
                string name = row.Off ? row.Text + " (" + row.Sub + ")" : row.Text;
                MediaText(g, name, small, dim, new RectangleF(left, y, w, Sx(20)), StringAlignment.Near);
                DisplaySlider(g, left, y + Sx(36), w, "sunmin", "warm", row.Off ? 0 : row.Value, row.Off ? Color.FromArgb(90, fg) : fg, dim,
                    row.Off || row.ValueChanged == null ? null : (Action<double>)(at => { row.Value = at; row.ValueChanged(at); }));
                y += Sx(60);
            }

            float cx = f.Left + f.Width / 2f;
            DisplayRound(g, cx - Sx(56), y + Sx(36), "dark", "Dark Mode", v.Dark, Color.FromArgb(94, 92, 230), fg, ToggleDark);
            DisplayRound(g, cx + Sx(56), y + Sx(36), "warm", "Night Light", v.Night == true, Color.FromArgb(255, 149, 0), fg, ToggleNight);
            y += Sx(100);

            if (v.Warmth >= 0)
            {
                MediaText(g, "Night Light Warmth", small, dim, new RectangleF(left, y, w, Sx(20)), StringAlignment.Near);
                DisplaySlider(g, left, y + Sx(36), w, "sunmin", "moon", v.Warmth / 100.0, fg, dim,
                    at => { v.Warmth = (int)Math.Round(at * 100); NightLight.SetStrengthLatest(v.Warmth); });
            }

            var more = new Rectangle(left - Sx(8), f.Bottom - Sx(46), w + Sx(16), Sx(32));
            FillRound(g, more, more.Height / 2f, Color.FromArgb(v.Hits.Count == v.Hover ? 56 : 22, fg));
            MediaText(g, "Display Settings…", small, fg, more, StringAlignment.Center);
            v.Hits.Add(new KeyValuePair<Rectangle, Action>(more, () => { BeginClose(); Panels.OpenDisplaySettings(); }));
        }

        void DisplaySlider(Graphics g, int left, int cy, int w, string low, string high, double value, Color fg, Color dim, Action<double> set)
        {
            float s = PanelRow.Scale;
            CcGlyphs.Draw(g, low, left + Sx(7), cy, 0.7f * s, dim);
            var track = new Rectangle(left + Sx(24), cy - Sx(3), w - Sx(52), Sx(6));
            MediaBar(g, track, value, fg);
            SliderKnob.Draw(g, track, value, set != null && media.Dragging == media.Bars.Count, s, fg, Color.FromArgb(62, fg), set == null ? null : "media" + media.Bars.Count, () => { if (media != null) MediaRefresh(); });
            CcGlyphs.Draw(g, high, track.Right + Sx(18), cy, 0.75f * s, dim);
            if (set != null) media.Bars.Add(new DisplayBar { Track = track, Hit = new Rectangle(track.Left - Sx(4), cy - Sx(12), track.Width + Sx(8), Sx(24)), Set = set, Value = value, Brightness = high == "warm" });
        }

        void DisplayRound(Graphics g, float cx, float cy, string glyph, string label, bool on, Color accent, Color fg, Action click)
        {
            int size = Sx(48);
            var r = new RectangleF(cx - size / 2f, cy - Sx(30), size, size);
            bool hot = media.Hits.Count == media.Hover;
            using (var b = new SolidBrush(on ? accent : Color.FromArgb(hot ? 60 : 34, fg))) g.FillEllipse(b, r);
            if (on && hot) using (var b = new SolidBrush(Color.FromArgb(30, Color.White))) g.FillEllipse(b, r);
            CcGlyphs.Draw(g, glyph, cx, r.Top + size / 2f, 1.05f * PanelRow.Scale, on ? Color.White : fg);
            MediaText(g, label, small, fg, new RectangleF(cx - Sx(54), r.Bottom + Sx(6), Sx(108), Sx(18)), StringAlignment.Center);
            media.Hits.Add(new KeyValuePair<Rectangle, Action>(Rectangle.Round(new RectangleF(r.Left, r.Top, r.Width, r.Height + Sx(24))), click));
        }

        void DisplayDrag(int x)
        {
            MediaView v = media;
            if (v.Dragging < 0 || v.Dragging >= v.Bars.Count) return;
            DisplayBar bar = v.Bars[v.Dragging];
            bar.Set(Math.Max(0, Math.Min(1, (x - bar.Track.Left) / (double)bar.Track.Width)));
            MediaRefresh();
        }

        // What the panel shows, for the 200 ms poll: true when something changed outside it.
        bool DisplayPoll()
        {
            MediaView v = media;
            if (v.Dragging >= 0) return false;
            foreach (PanelRow r in v.Screens) if (r.Sync != null) r.Sync();
            DisplayRead();
            if (v.Light != Theme.Light) // Dark Mode switched: the card's glass follows
            {
                v.Light = Theme.Light;
                v.Glass.Dispose(); v.Tint.Dispose(); MediaGlass();
            }
            string now = v.Dark + "|" + v.Night + "|" + v.Warmth + "|" + v.Light + "|" + string.Join(",", v.Screens.Select(r => r.Value.ToString("0.00")).ToArray());
            if (now == v.Seen) return false;
            v.Seen = now;
            return true;
        }
    }

    static partial class Panels
    {
        internal static void OpenDisplaySettings() { Open("ms-settings:display")(); }
        internal static void OpenNightLightSettings() { Open("ms-settings:nightlight")(); }
    }
}
