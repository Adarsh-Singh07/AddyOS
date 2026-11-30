// Weather (Open-Meteo, no key) and world clocks. The city is island-city, else the main city of the Windows time zone.
// Fetching is in WeatherData.cs, drawing in WeatherArt.cs and WeatherUi.cs.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace MacDock
{
    sealed class Weather
    {
        public string City, Query;
        public int Temp, High, Low, Code;
        public bool Day;
        public DateTime Fetched;
        public int[] HourTemps, HourCodes; // the next few hours, for the dock widget
        public string[] HourTimes;
        public double Lat, Lon;
    }

    static class Cities
    {
        // Name, Windows time zone id.
        static readonly string[,] table =
        {
            { "New Delhi", "India Standard Time" }, { "Mumbai", "India Standard Time" }, { "Bengaluru", "India Standard Time" }, { "Kolkata", "India Standard Time" },
            { "London", "GMT Standard Time" }, { "Dublin", "GMT Standard Time" }, { "Paris", "Romance Standard Time" }, { "Madrid", "Romance Standard Time" },
            { "Berlin", "W. Europe Standard Time" }, { "Rome", "W. Europe Standard Time" }, { "Amsterdam", "W. Europe Standard Time" }, { "Moscow", "Russian Standard Time" },
            { "Istanbul", "Turkey Standard Time" }, { "Cairo", "Egypt Standard Time" }, { "Johannesburg", "South Africa Standard Time" }, { "Dubai", "Arabian Standard Time" },
            { "Karachi", "Pakistan Standard Time" }, { "Dhaka", "Bangladesh Standard Time" }, { "Kathmandu", "Nepal Standard Time" }, { "Bangkok", "SE Asia Standard Time" },
            { "Jakarta", "SE Asia Standard Time" }, { "Singapore", "Singapore Standard Time" }, { "Hong Kong", "China Standard Time" }, { "Beijing", "China Standard Time" },
            { "Shanghai", "China Standard Time" }, { "Tokyo", "Tokyo Standard Time" }, { "Seoul", "Korea Standard Time" }, { "Sydney", "AUS Eastern Standard Time" },
            { "Melbourne", "AUS Eastern Standard Time" }, { "Auckland", "New Zealand Standard Time" }, { "New York", "Eastern Standard Time" }, { "Toronto", "Eastern Standard Time" },
            { "Chicago", "Central Standard Time" }, { "Denver", "Mountain Standard Time" }, { "Los Angeles", "Pacific Standard Time" }, { "San Francisco", "Pacific Standard Time" },
            { "Vancouver", "Pacific Standard Time" }, { "Honolulu", "Hawaiian Standard Time" }, { "Sao Paulo", "E. South America Standard Time" }, { "Buenos Aires", "Argentina Standard Time" },
            { "Chennai", "India Standard Time" }, { "Hyderabad", "India Standard Time" }, { "Pune", "India Standard Time" }, { "Ahmedabad", "India Standard Time" },
            { "Colombo", "Sri Lanka Standard Time" },
            { "Lisbon", "GMT Standard Time" },
            { "Reykjavik", "Greenwich Standard Time" },
            { "Brussels", "Romance Standard Time" }, { "Copenhagen", "Romance Standard Time" },
            { "Zurich", "W. Europe Standard Time" }, { "Vienna", "W. Europe Standard Time" }, { "Stockholm", "W. Europe Standard Time" }, { "Oslo", "W. Europe Standard Time" },
            { "Prague", "Central Europe Standard Time" }, { "Budapest", "Central Europe Standard Time" },
            { "Warsaw", "Central European Standard Time" },
            { "Athens", "GTB Standard Time" },
            { "Helsinki", "FLE Standard Time" }, { "Kyiv", "FLE Standard Time" },
            { "Jerusalem", "Israel Standard Time" },
            { "Riyadh", "Arab Standard Time" }, { "Doha", "Arab Standard Time" },
            { "Abu Dhabi", "Arabian Standard Time" },
            { "Tehran", "Iran Standard Time" },
            { "Kabul", "Afghanistan Standard Time" },
            { "Tashkent", "West Asia Standard Time" },
            { "Yangon", "Myanmar Standard Time" },
            { "Hanoi", "SE Asia Standard Time" },
            { "Kuala Lumpur", "Singapore Standard Time" }, { "Manila", "Singapore Standard Time" },
            { "Taipei", "Taipei Standard Time" },
            { "Perth", "W. Australia Standard Time" },
            { "Adelaide", "Cen. Australia Standard Time" },
            { "Brisbane", "E. Australia Standard Time" },
            { "Fiji", "Fiji Standard Time" },
            { "Nairobi", "E. Africa Standard Time" },
            { "Lagos", "W. Central Africa Standard Time" },
            { "Casablanca", "Morocco Standard Time" },
            { "Cape Town", "South Africa Standard Time" },
            { "Boston", "Eastern Standard Time" }, { "Washington DC", "Eastern Standard Time" }, { "Miami", "Eastern Standard Time" }, { "Montreal", "Eastern Standard Time" },
            { "Dallas", "Central Standard Time" }, { "Houston", "Central Standard Time" },
            { "Mexico City", "Central Standard Time (Mexico)" },
            { "Phoenix", "US Mountain Standard Time" },
            { "Seattle", "Pacific Standard Time" },
            { "Anchorage", "Alaskan Standard Time" },
            { "Bogota", "SA Pacific Standard Time" }, { "Lima", "SA Pacific Standard Time" },
            { "Santiago", "Pacific SA Standard Time" },
            { "Caracas", "Venezuela Standard Time" },
            { "Halifax", "Atlantic Standard Time" },
        };

        public static IEnumerable<string> Names() { for (int i = 0; i < table.GetLength(0); i++) yield return table[i, 0]; }

        public static string ForZone(string zoneId)
        {
            for (int i = 0; i < table.GetLength(0); i++) if (table[i, 1] == zoneId) return table[i, 0];
            return "London";
        }

        public static TimeZoneInfo Zone(string city)
        {
            for (int i = 0; i < table.GetLength(0); i++)
                if (string.Equals(table[i, 0], city, StringComparison.OrdinalIgnoreCase))
                    try { return TimeZoneInfo.FindSystemTimeZoneById(table[i, 1]); } catch { return null; }
            return null;
        }
    }

    sealed partial class IslandForm
    {
        int WeatherRowH { get { return (int)(92 * Ds); } }
        int WeatherHeight() { return WeatherRowH; }

        static string Condition(int c)
        {
            if (c == 0) return "Clear";
            if (c <= 2) return "Partly Cloudy";
            if (c == 3) return "Cloudy";
            if (c <= 48) return "Fog";
            if (c <= 57) return "Drizzle";
            if (c <= 67) return "Rain";
            if (c <= 77) return "Snow";
            if (c <= 82) return "Showers";
            if (c <= 86) return "Snow Showers";
            return "Thunderstorm";
        }
    }
}
