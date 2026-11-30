// The user's region, for everything that depends on where they are (Island and desktop widgets alike): detected
// from Windows' region and time zone, or chosen in Settings > Widgets (dock.txt: region, empty = automatic).
// It sets holidays, stock lists and market hours, gold currency and unit, weather units, cricket order and whether
// the India-only mutual fund prices apply. Nothing here goes online.

using System;
using System.Collections.Generic;
using System.Linq;

namespace MacDock
{
    sealed class RegionInfoRow
    {
        public string Code, Name, Currency, Symbol, GoldUnit, Stocks, Zone, Team;
        public double GoldGrams;
        public TimeSpan Open, Close; // the main exchange, local time there
    }

    static class UserRegion
    {
        const double Ounce = 31.1034768;

        static RegionInfoRow R(string code, string name, string currency, string symbol, double grams, string unit, string stocks, string zone, int openH, int openM, int closeH, int closeM, string team)
        {
            return new RegionInfoRow { Code = code, Name = name, Currency = currency, Symbol = symbol, GoldGrams = grams, GoldUnit = unit, Stocks = stocks, Zone = zone,
                Open = new TimeSpan(openH, openM, 0), Close = new TimeSpan(closeH, closeM, 0), Team = team };
        }

        public static readonly RegionInfoRow[] All =
        {
            R("IN", "India", "INR", "₹", 10, "10 g", "^NSEI, ^BSESN, RELIANCE.NS, TCS.NS", "India Standard Time", 9, 15, 15, 30, "India"),
            R("US", "United States", "USD", "$", Ounce, "oz", "^GSPC, ^IXIC, AAPL, MSFT", "Eastern Standard Time", 9, 30, 16, 0, "United States"),
            R("GB", "United Kingdom", "GBP", "£", 1, "g", "^FTSE, SHEL.L, AZN.L, HSBA.L", "GMT Standard Time", 8, 0, 16, 30, "England"),
            R("AE", "United Arab Emirates", "AED", "AED ", 1, "g", "^GSPC, ^IXIC, EMAAR.AE", "Arabian Standard Time", 10, 0, 15, 0, "United Arab Emirates"),
            R("CA", "Canada", "CAD", "C$", Ounce, "oz", "^GSPTSE, SHOP.TO, RY.TO", "Eastern Standard Time", 9, 30, 16, 0, "Canada"),
            R("AU", "Australia", "AUD", "A$", Ounce, "oz", "^AXJO, BHP.AX, CBA.AX", "AUS Eastern Standard Time", 10, 0, 16, 0, "Australia"),
            R("DE", "Germany", "EUR", "€", 1, "g", "^GDAXI, SAP.DE, SIE.DE", "W. Europe Standard Time", 9, 0, 17, 30, "Germany"),
            R("FR", "France", "EUR", "€", 1, "g", "^FCHI, MC.PA, OR.PA", "Romance Standard Time", 9, 0, 17, 30, "France"),
            R("SG", "Singapore", "SGD", "S$", 1, "g", "^STI, D05.SI, O39.SI", "Singapore Standard Time", 9, 0, 17, 0, "Singapore"),
            R("JP", "Japan", "JPY", "¥", 1, "g", "^N225, 7203.T, 6758.T", "Tokyo Standard Time", 9, 0, 15, 30, "Japan"),
        };

        public static string Chosen { get { return (SetCfg.Get("region") ?? "").Trim().ToUpperInvariant(); } }
        public static string Code { get { string c = Chosen; return c.Length > 0 ? c : Holidays.AutoRegion; } }

        // A country that is not in the table: dollars per gram, world indices.
        public static RegionInfoRow Now
        {
            get
            {
                string code = Code;
                return Array.Find(All, x => x.Code == code) ?? R(code, code.Length > 0 ? code : "Other", "USD", "$", 1, "g", "^GSPC, ^IXIC, AAPL, MSFT", "Eastern Standard Time", 9, 30, 16, 0, "");
            }
        }

        public static bool Funds { get { return Code == "IN"; } }
        public static bool Fahrenheit { get { return Code == "US"; } }
        public static bool Miles { get { return Code == "US" || Code == "GB"; } }

        public static bool MarketOpen(DateTime utc)
        {
            RegionInfoRow r = Now;
            try
            {
                DateTime t = TimeZoneInfo.ConvertTimeFromUtc(utc, TimeZoneInfo.FindSystemTimeZoneById(r.Zone));
                bool weekend = t.DayOfWeek == DayOfWeek.Saturday || t.DayOfWeek == DayOfWeek.Sunday;
                return !weekend && t.TimeOfDay >= r.Open && t.TimeOfDay <= r.Close;
            }
            catch (Exception) { return true; } // an unknown time zone: refresh as if open
        }

        public static void Set(string code)
        {
            SetCfg.Set("region", string.IsNullOrEmpty(code) ? null : code, false);
            WeatherFeed.Poke();
            foreach (NetFeed f in DeskNet.All) f.Want(true);
        }
    }

    sealed partial class SettingsForm
    {
        void RegionRow(SetCard card)
        {
            var options = new List<string> { "Automatic (" + Holidays.AutoRegion + ")" };
            options.AddRange(UserRegion.All.Select(x => x.Name));
            int at = Array.FindIndex(UserRegion.All, x => x.Code == UserRegion.Chosen) + 1;
            PickerRow(card, "Region for widgets", options.ToArray(), at, n => { UserRegion.Set(n == 0 ? null : UserRegion.All[n - 1].Code); return true; }, "Could not save the region.");
        }
    }
}
