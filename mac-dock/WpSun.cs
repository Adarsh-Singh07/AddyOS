// "Time of day" schedule: sunrise, solar noon and sunset worked out here (NOAA's formulas) for a typed city or the PC's
// time zone, and which two of the four photographs to mix at a given moment. Nothing goes over the network.

using System;
using System.Collections.Generic;

namespace MacDock
{
    static class WpSun
    {
        public sealed class Place
        {
            public string Name; public double Lat, Lon;
            public Place(string name, double lat, double lon) { Name = name; Lat = lat; Lon = lon; }
        }

        static Place P(string n, double la, double lo) { return new Place(n, la, lo); }

        static readonly Place[] Cities =
        {
            P("New Delhi", 28.61, 77.21), P("Delhi", 28.61, 77.21), P("Mumbai", 19.08, 72.88), P("Bengaluru", 12.97, 77.59), P("Bangalore", 12.97, 77.59),
            P("Kolkata", 22.57, 88.36), P("Chennai", 13.08, 80.27), P("Hyderabad", 17.39, 78.49), P("Pune", 18.52, 73.86), P("Ahmedabad", 23.02, 72.57),
            P("Jaipur", 26.91, 75.79), P("Lucknow", 26.85, 80.95), P("Chandigarh", 30.73, 76.78), P("Patna", 25.59, 85.14), P("Bhopal", 23.26, 77.41),
            P("Indore", 22.72, 75.86), P("Nagpur", 21.15, 79.09), P("Surat", 21.17, 72.83), P("Kochi", 9.93, 76.27), P("Guwahati", 26.14, 91.74),
            P("Kathmandu", 27.72, 85.32), P("Dhaka", 23.81, 90.41), P("Karachi", 24.86, 67.01), P("Lahore", 31.55, 74.34), P("Colombo", 6.93, 79.85),
            P("Dubai", 25.20, 55.27), P("Riyadh", 24.71, 46.68), P("Tehran", 35.69, 51.39), P("Istanbul", 41.01, 28.98), P("Moscow", 55.76, 37.62),
            P("London", 51.51, -0.13), P("Paris", 48.86, 2.35), P("Berlin", 52.52, 13.40), P("Madrid", 40.42, -3.70), P("Rome", 41.90, 12.50),
            P("Amsterdam", 52.37, 4.90), P("Stockholm", 59.33, 18.07), P("Cairo", 30.04, 31.24), P("Lagos", 6.52, 3.38), P("Nairobi", -1.29, 36.82),
            P("Johannesburg", -26.20, 28.05), P("Singapore", 1.35, 103.82), P("Bangkok", 13.76, 100.50), P("Jakarta", -6.21, 106.85), P("Hong Kong", 22.32, 114.17),
            P("Beijing", 39.90, 116.41), P("Shanghai", 31.23, 121.47), P("Tokyo", 35.68, 139.69), P("Seoul", 37.57, 126.98), P("Sydney", -33.87, 151.21),
            P("Melbourne", -37.81, 144.96), P("Auckland", -36.85, 174.76), P("New York", 40.71, -74.01), P("Toronto", 43.65, -79.38), P("Chicago", 41.88, -87.63),
            P("Denver", 39.74, -104.99), P("Los Angeles", 34.05, -118.24), P("San Francisco", 37.77, -122.42), P("Seattle", 47.61, -122.33), P("Vancouver", 49.28, -123.12),
            P("Mexico City", 19.43, -99.13), P("Sao Paulo", -23.55, -46.63), P("Buenos Aires", -34.60, -58.38), P("Honolulu", 21.31, -157.86), P("Anchorage", 61.22, -149.90)
        };

        // Windows time zone id -> a city in it, used when no city is typed.
        static readonly string[,] Zones =
        {
            { "India Standard Time", "New Delhi" }, { "Nepal Standard Time", "Kathmandu" }, { "Pakistan Standard Time", "Karachi" }, { "Bangladesh Standard Time", "Dhaka" },
            { "Sri Lanka Standard Time", "Colombo" }, { "Arabian Standard Time", "Dubai" }, { "Arab Standard Time", "Riyadh" }, { "GMT Standard Time", "London" },
            { "W. Europe Standard Time", "Berlin" }, { "Romance Standard Time", "Paris" }, { "Russian Standard Time", "Moscow" }, { "Singapore Standard Time", "Singapore" },
            { "China Standard Time", "Shanghai" }, { "Tokyo Standard Time", "Tokyo" }, { "Korea Standard Time", "Seoul" }, { "AUS Eastern Standard Time", "Sydney" },
            { "New Zealand Standard Time", "Auckland" }, { "Eastern Standard Time", "New York" }, { "Central Standard Time", "Chicago" },
            { "Mountain Standard Time", "Denver" }, { "Pacific Standard Time", "Los Angeles" }, { "E. South America Standard Time", "Sao Paulo" }
        };

        // The city in the table whose name is, or starts with, the typed text; null when none does.
        public static Place Find(string typed)
        {
            typed = (typed ?? "").Trim();
            if (typed.Length == 0) return null;
            Place p = Array.Find(Cities, c => string.Equals(c.Name, typed, StringComparison.OrdinalIgnoreCase));
            if (p == null && typed.Length >= 3) p = Array.Find(Cities, c => c.Name.StartsWith(typed, StringComparison.OrdinalIgnoreCase));
            return p;
        }

        public static Place Current(string typed)
        {
            Place p = Find(typed);
            if (p != null) return p;
            TimeZoneInfo tz = TimeZoneInfo.Local;
            for (int i = 0; i < Zones.GetLength(0); i++) if (Zones[i, 0] == tz.Id) return Find(Zones[i, 1]);
            return new Place("your time zone", 35, tz.BaseUtcOffset.TotalHours * 15);
        }

        // UTC times for the solar day whose noon falls on this UTC date.
        public static void Times(DateTime date, Place at, out DateTime rise, out DateTime noon, out DateTime set)
        {
            double g = 2 * Math.PI / 365 * (date.DayOfYear - 0.5);
            double eq = 229.18 * (0.000075 + 0.001868 * Math.Cos(g) - 0.032077 * Math.Sin(g) - 0.014615 * Math.Cos(2 * g) - 0.040849 * Math.Sin(2 * g));
            double dec = 0.006918 - 0.399912 * Math.Cos(g) + 0.070257 * Math.Sin(g) - 0.006758 * Math.Cos(2 * g) + 0.000907 * Math.Sin(2 * g) - 0.002697 * Math.Cos(3 * g) + 0.00148 * Math.Sin(3 * g);
            double lat = at.Lat * Math.PI / 180;
            double cos = Math.Cos(90.833 * Math.PI / 180) / (Math.Cos(lat) * Math.Cos(dec)) - Math.Tan(lat) * Math.Tan(dec);
            double ha = Math.Acos(Math.Max(-1, Math.Min(1, cos))) * 180 / Math.PI;
            double mid = 720 - 4 * at.Lon - eq;
            DateTime day = DateTime.SpecifyKind(date.Date, DateTimeKind.Utc);
            noon = day.AddMinutes(mid); rise = day.AddMinutes(mid - 4 * ha); set = day.AddMinutes(mid + 4 * ha);
        }

        // Photo From (0 dawn, 1 midday, 2 late afternoon, 3 night) mixed with photo To by Mix (0..1).
        public struct Blend { public int From, To; public float Mix; }

        public static Blend At(DateTime utc, Place at)
        {
            var marks = new List<KeyValuePair<DateTime, int>>();
            for (int d = -2; d <= 2; d++)
            {
                DateTime rise, noon, set;
                Times(utc.Date.AddDays(d), at, out rise, out noon, out set);
                DateTime late = set.AddMinutes(-90);
                if (late <= noon) late = noon.AddMinutes(1);
                DateTime night = set.AddMinutes(60);
                if (night <= late) night = late.AddMinutes(1);
                marks.Add(new KeyValuePair<DateTime, int>(rise, 0));
                marks.Add(new KeyValuePair<DateTime, int>(noon, 1));
                marks.Add(new KeyValuePair<DateTime, int>(late, 2));
                marks.Add(new KeyValuePair<DateTime, int>(night, 3));
            }
            marks.Sort((a, b) => a.Key.CompareTo(b.Key));
            int i = 0;
            while (i < marks.Count - 2 && marks[i + 1].Key <= utc) i++;
            double span = (marks[i + 1].Key - marks[i].Key).TotalSeconds;
            double t = span <= 0 ? 0 : (utc - marks[i].Key).TotalSeconds / span;
            t = Math.Round(Math.Max(0, Math.Min(1, t)) * 500) / 500; // steps too small to see are not worth a redraw
            return new Blend { From = marks[i].Value, To = marks[i + 1].Value, Mix = (float)t };
        }
    }
}
