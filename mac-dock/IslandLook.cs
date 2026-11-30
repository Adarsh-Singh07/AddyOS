// Card colours (a tint per card, or a colour taken from the wallpaper) and place-based Smart Stack suggestions
// (a card of your choice while connected to a given network).
// Settings (dock.txt): island-tint (all cards), island-tint-<card id>, island-places ("network>card|...").

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;

namespace MacDock
{
    static class IslandTints
    {
        public static readonly string[] Values = { "none", "wallpaper", "blue", "green", "orange", "pink", "purple", "teal" };
        public static readonly string[] Names = { "None", "Follow wallpaper", "Blue", "Green", "Orange", "Pink", "Purple", "Teal" };
        static readonly Color[] colours =
        {
            Color.Empty, Color.Empty, Color.FromArgb(10, 132, 255), Color.FromArgb(48, 209, 88), Color.FromArgb(255, 159, 10),
            Color.FromArgb(255, 55, 95), Color.FromArgb(191, 90, 242), Color.FromArgb(64, 200, 224)
        };

        static Bitmap sampled;
        static Color accent = Color.Empty;

        // The wallpaper's strongest colour: hues are weighted by how saturated and bright each sample is.
        static Color Wallpaper()
        {
            WallpaperThumb.Want();
            Bitmap bmp = WallpaperThumb.Image;
            if (bmp == null || bmp == sampled) return accent;
            try
            {
                var weight = new double[12];
                var sum = new double[12, 3];
                lock (bmp)
                    for (int y = 0; y < 24; y++)
                        for (int x = 0; x < 40; x++)
                        {
                            Color p = bmp.GetPixel(x * bmp.Width / 40, y * bmp.Height / 24);
                            double w = p.GetSaturation() * (1 - Math.Abs(p.GetBrightness() - 0.55));
                            int h = (int)(p.GetHue() / 30) % 12;
                            weight[h] += w; sum[h, 0] += p.R * w; sum[h, 1] += p.G * w; sum[h, 2] += p.B * w;
                        }
                int best = Array.IndexOf(weight, weight.Max());
                accent = weight[best] < 1 ? Color.Empty : Color.FromArgb((int)(sum[best, 0] / weight[best]), (int)(sum[best, 1] / weight[best]), (int)(sum[best, 2] / weight[best]));
                sampled = bmp;
            }
            catch (InvalidOperationException) { } // in use this frame: sampled on a later one
            return accent;
        }

        public static Color For(string cardId)
        {
            string v = SetCfg.Get("island-tint-" + cardId) ?? SetCfg.Get("island-tint");
            int i = v == null ? 0 : Array.IndexOf(Values, v);
            return i == 1 ? Wallpaper() : i > 1 ? colours[i] : Color.Empty;
        }
    }

    static class IslandPlaces
    {
        static string network = "";
        static DateTime read = DateTime.MinValue;

        // The connected network's name (Wi-Fi SSID or connection name), read at most every 20 s.
        public static string Network()
        {
            if ((DateTime.Now - read).TotalSeconds < 20) return network;
            read = DateTime.Now;
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    object p = Rt.CallStatic(Rt.Winrt("Windows.Networking.Connectivity.NetworkInformation"), "GetInternetConnectionProfile");
                    network = p == null ? "" : ((string)Rt.Get(p, "ProfileName")).Replace("|", " ").Replace(">", " ").Replace("=", " ");
                }
                catch (Exception ex) { Program.Log(ex); }
            });
            return network;
        }

        static List<string> Rules() { return (SetCfg.Get("island-places") ?? "").Split('|').Where(x => x.IndexOf('>') > 0).ToList(); }

        public static string CardFor(string net)
        {
            string rule = Rules().FirstOrDefault(x => x.StartsWith(net + ">", StringComparison.OrdinalIgnoreCase));
            return rule == null || net.Length == 0 ? null : rule.Substring(net.Length + 1);
        }

        public static void Set(string net, string card)
        {
            List<string> l = Rules();
            l.RemoveAll(x => x.StartsWith(net + ">", StringComparison.OrdinalIgnoreCase));
            if (card != null) l.Add(net + ">" + card);
            SetCfg.Set("island-places", l.Count == 0 ? null : string.Join("|", l.ToArray()), false);
        }
    }

    sealed partial class IslandForm
    {
        void DrawTint(Graphics g, RectangleF tile, string cardId, int alpha)
        {
            Color c = IslandTints.For(cardId);
            if (c.IsEmpty || tile.Width < 2 || tile.Height < 2) return;
            using (var p = Continuous(tile, IslandTheme.CardRadius))
            using (var b = new SolidBrush(A(Color.FromArgb(44, c), alpha)))
            using (var edge = new Pen(A(Color.FromArgb(90, c), alpha), 1f))
            { g.FillPath(b, p); g.DrawPath(edge, p); }
        }
    }

    sealed partial class SettingsForm
    {
        static string tintCard = "media"; // the card whose colour is being chosen

        void CardColourSettings()
        {
            Head("Card colours");
            SetCard c = NewCard();
            ChoiceRow(c, "All cards", "island-tint", IslandTints.Values, IslandTints.Names);
            string[] ids = { "media", "activities", "calendar", "weather", "worldclock", "controls", "battery", "system", "storage", "network", "month", "liveactivity", "multitimer", "shotstrip", "note", "countdown", "converter", "ai-apps", "tools" };
            int at = Math.Max(0, Array.IndexOf(ids, tintCard));
            Link(c, "Colour one card", IslandCardOrder.Name(ids[at]), () => { tintCard = ids[(at + 1) % ids.Length]; BuildPage(current); });
            ChoiceRow(c, IslandCardOrder.Name(ids[at]) + " colour", "island-tint-" + ids[at], IslandTints.Values, IslandTints.Names);
        }

        void ControlsCardToggle(SetCard c) { HubToggle(c, "Controls card (toggles, brightness, volume, hotspot)", "island-controls", true); }

        void PlaceCardSettings()
        {
            Head("Places");
            string net = IslandPlaces.Network();
            if (net.Length == 0) { Note("Reopen this page while connected to a network to choose a card for that place."); return; }
            SetCard c = NewCard();
            string[] places = { "calendar", "reminders", "weather", "media", "controls", "multitimer", "rings", "countdown", "note", "recentfiles" };
            string cur = IslandPlaces.CardFor(net);
            int p = Array.IndexOf(places, cur);
            Link(c, "Card to show on " + Typography.Safe(net), p < 0 ? "None" : IslandCardOrder.Name(places[p]), () =>
            {
                IslandPlaces.Set(net, p + 1 < places.Length ? places[p + 1] : null);
                BuildPage(current);
            });
            Note("Place cards are used by Smart Rotate (under Smart Stack card order, above), after music, activities and meetings.");
        }
    }
}
