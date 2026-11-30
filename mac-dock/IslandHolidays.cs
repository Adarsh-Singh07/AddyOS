// Public holidays by region, computed offline. Fixed and rule-based dates work for any year; India's moon-based
// festivals come from a table for 2025-2027 (announced dates can move by a day).
// Settings (dock.txt): island-calendar-region (empty = automatic, from the Windows region and time zone), island-calendar-holidays (on).

using System;
using System.Collections.Generic;
using System.Globalization;

namespace MacDock
{
    static class Holidays
    {
        public static readonly string[] Regions = { "IN", "US", "GB", "CA", "AU", "DE", "FR" };

        public static bool On { get { return SetCfg.GetBool("island-calendar-holidays", true); } }

        public static string WindowsRegion
        {
            get { try { return RegionInfo.CurrentRegion.TwoLetterISORegionName.ToUpperInvariant(); } catch { return ""; } }
        }

        // Windows time zones and the countries on them; the first is assumed when the Windows region is none of them.
        static readonly string[][] zones =
        {
            new[] { "India Standard Time", "IN" }, new[] { "GMT Standard Time", "GB", "IE", "PT" },
            new[] { "Eastern Standard Time", "US", "CA" }, new[] { "Central Standard Time", "US", "CA", "MX" },
            new[] { "Mountain Standard Time", "US", "CA", "MX" }, new[] { "Pacific Standard Time", "US", "CA", "MX" },
            new[] { "AUS Eastern Standard Time", "AU" }, new[] { "AUS Central Standard Time", "AU" }, new[] { "W. Australia Standard Time", "AU" },
            new[] { "Romance Standard Time", "FR", "ES", "BE", "DK" }, new[] { "W. Europe Standard Time", "DE", "IT", "NL", "AT", "CH", "SE", "NO" },
        };

        // The Windows region, unless the time zone says the PC is somewhere else.
        public static string AutoRegion
        {
            get
            {
                string region = WindowsRegion, zone = TimeZoneInfo.Local.Id;
                foreach (string[] z in zones)
                    if (z[0] == zone) return Array.IndexOf(z, region, 1) > 0 ? region : z[1];
                return region;
            }
        }

        public static string Region
        {
            get
            {
                string r = (SetCfg.Get("island-calendar-region") ?? "").Trim().ToUpperInvariant();
                return r.Length > 0 ? r : UserRegion.Code; // its own choice first, then the widgets' region
            }
        }

        static string cacheKey;
        static Dictionary<DateTime, string> cache = new Dictionary<DateTime, string>();

        // The holiday on this day, or null.
        public static string NameOn(DateTime day)
        {
            if (!On) return null;
            string region = Region, key = region + day.Year;
            string name;
            lock (Regions)
            {
                if (key != cacheKey) { cache = Year(region, day.Year); cacheKey = key; }
                return cache.TryGetValue(day.Date, out name) ? name : null;
            }
        }

        public static Dictionary<DateTime, string> Year(string region, int y)
        {
            var l = new Dictionary<DateTime, string>();
            Action<DateTime, string> add = (d, n) => { string have; l[d] = l.TryGetValue(d, out have) ? have + ", " + n : n; };
            Action<int, int, string> on = (m, d, n) => add(new DateTime(y, m, d), n);
            // nth weekday of a month; nth < 0 counts from the end
            Action<int, DayOfWeek, int, string> nth = (m, dow, k, n) =>
            {
                DateTime d = k > 0 ? new DateTime(y, m, 1) : new DateTime(y, m, DateTime.DaysInMonth(y, m));
                while (d.DayOfWeek != dow) d = d.AddDays(k > 0 ? 1 : -1);
                add(d.AddDays(7 * (k > 0 ? k - 1 : k + 1)), n);
            };
            // a holiday on a weekend is taken on the next free weekday
            Action<int, int, string> observed = (m, d, n) =>
            {
                DateTime day = new DateTime(y, m, d);
                if (day.DayOfWeek != DayOfWeek.Saturday && day.DayOfWeek != DayOfWeek.Sunday) { add(day, n); return; }
                add(day, n);
                do day = day.AddDays(1); while (day.DayOfWeek == DayOfWeek.Saturday || day.DayOfWeek == DayOfWeek.Sunday || l.ContainsKey(day));
                add(day, n + " (observed)");
            };
            DateTime easter = Easter(y);
            Action<int, string> east = (off, n) => add(easter.AddDays(off), n);

            switch (region)
            {
                case "IN":
                    on(1, 1, "New Year's Day"); on(1, 26, "Republic Day"); on(4, 14, "Ambedkar Jayanti"); on(5, 1, "May Day");
                    on(8, 15, "Independence Day"); on(10, 2, "Gandhi Jayanti"); on(12, 25, "Christmas Day"); east(-2, "Good Friday");
                    foreach (string e in IndiaMoving)
                    {
                        string[] p = e.Split('|');
                        DateTime d = DateTime.ParseExact(p[0], "yyyy-MM-dd", CultureInfo.InvariantCulture);
                        if (d.Year == y) add(d, p[1]);
                    }
                    break;
                case "US":
                    on(1, 1, "New Year's Day"); nth(1, DayOfWeek.Monday, 3, "Martin Luther King Jr. Day"); nth(2, DayOfWeek.Monday, 3, "Presidents' Day");
                    nth(5, DayOfWeek.Monday, -1, "Memorial Day"); on(6, 19, "Juneteenth"); on(7, 4, "Independence Day"); nth(9, DayOfWeek.Monday, 1, "Labor Day");
                    nth(10, DayOfWeek.Monday, 2, "Columbus Day"); on(11, 11, "Veterans Day"); nth(11, DayOfWeek.Thursday, 4, "Thanksgiving"); on(12, 25, "Christmas Day");
                    break;
                case "GB": // England and Wales
                    observed(1, 1, "New Year's Day"); east(-2, "Good Friday"); east(1, "Easter Monday"); nth(5, DayOfWeek.Monday, 1, "Early May bank holiday");
                    nth(5, DayOfWeek.Monday, -1, "Spring bank holiday"); nth(8, DayOfWeek.Monday, -1, "Summer bank holiday");
                    observed(12, 25, "Christmas Day"); observed(12, 26, "Boxing Day");
                    break;
                case "CA":
                    observed(1, 1, "New Year's Day"); east(-2, "Good Friday");
                    DateTime v = new DateTime(y, 5, 24); while (v.DayOfWeek != DayOfWeek.Monday) v = v.AddDays(-1); add(v, "Victoria Day");
                    observed(7, 1, "Canada Day"); nth(9, DayOfWeek.Monday, 1, "Labour Day"); on(9, 30, "Truth and Reconciliation Day");
                    nth(10, DayOfWeek.Monday, 2, "Thanksgiving"); on(11, 11, "Remembrance Day"); observed(12, 25, "Christmas Day"); observed(12, 26, "Boxing Day");
                    break;
                case "AU":
                    observed(1, 1, "New Year's Day"); observed(1, 26, "Australia Day"); east(-2, "Good Friday"); east(-1, "Easter Saturday"); east(1, "Easter Monday");
                    on(4, 25, "Anzac Day"); nth(6, DayOfWeek.Monday, 2, "King's Birthday"); observed(12, 25, "Christmas Day"); observed(12, 26, "Boxing Day");
                    break;
                case "DE": // nationwide holidays
                    on(1, 1, "New Year's Day"); east(-2, "Good Friday"); east(1, "Easter Monday"); on(5, 1, "Labour Day"); east(39, "Ascension Day");
                    east(50, "Whit Monday"); on(10, 3, "German Unity Day"); on(12, 25, "Christmas Day"); on(12, 26, "Second Christmas Day");
                    break;
                case "FR":
                    on(1, 1, "New Year's Day"); east(1, "Easter Monday"); on(5, 1, "Labour Day"); on(5, 8, "Victory Day"); east(39, "Ascension Day");
                    east(50, "Whit Monday"); on(7, 14, "Bastille Day"); on(8, 15, "Assumption Day"); on(11, 1, "All Saints' Day"); on(11, 11, "Armistice Day");
                    on(12, 25, "Christmas Day");
                    break;
            }
            return l;
        }

        // Anonymous Gregorian computus.
        static DateTime Easter(int y)
        {
            int a = y % 19, b = y / 100, c = y % 100, d = b / 4, e = b % 4, f = (b + 8) / 25, g = (b - f + 1) / 3;
            int h = (19 * a + b - d - g + 15) % 30, i = c / 4, k = c % 4, L = (32 + 2 * e + 2 * i - h - k) % 7, m = (a + 11 * h + 22 * L) / 451;
            int n = h + L - 7 * m + 114;
            return new DateTime(y, n / 31, n % 31 + 1);
        }

        static readonly string[] IndiaMoving =
        {
            "2025-02-26|Maha Shivaratri", "2025-03-14|Holi", "2025-03-31|Eid al-Fitr", "2025-04-06|Ram Navami", "2025-04-10|Mahavir Jayanti",
            "2025-05-12|Buddha Purnima", "2025-06-07|Eid al-Adha", "2025-07-06|Muharram", "2025-08-16|Janmashtami", "2025-08-27|Ganesh Chaturthi",
            "2025-09-05|Milad-un-Nabi", "2025-10-02|Dussehra", "2025-10-20|Diwali", "2025-11-05|Guru Nanak Jayanti",
            "2026-02-15|Maha Shivaratri", "2026-03-04|Holi", "2026-03-21|Eid al-Fitr", "2026-03-26|Ram Navami", "2026-03-31|Mahavir Jayanti",
            "2026-05-01|Buddha Purnima", "2026-05-27|Eid al-Adha", "2026-06-26|Muharram", "2026-08-26|Milad-un-Nabi", "2026-09-04|Janmashtami",
            "2026-09-14|Ganesh Chaturthi", "2026-10-20|Dussehra", "2026-11-08|Diwali", "2026-11-24|Guru Nanak Jayanti",
            "2027-03-06|Maha Shivaratri", "2027-03-10|Eid al-Fitr", "2027-03-22|Holi", "2027-04-15|Ram Navami", "2027-04-19|Mahavir Jayanti",
            "2027-05-17|Eid al-Adha", "2027-05-20|Buddha Purnima", "2027-06-16|Muharram", "2027-08-15|Milad-un-Nabi", "2027-08-25|Janmashtami",
            "2027-09-04|Ganesh Chaturthi", "2027-10-09|Dussehra", "2027-10-29|Diwali", "2027-11-14|Guru Nanak Jayanti",
        };
    }

    sealed partial class SettingsForm
    {
        void CalendarRegionSettings(SetCard card)
        {
            Toggle(card, "Show holidays", Holidays.On, v => SetCfg.SetBool("island-calendar-holidays", v));
            string[] names = { "India", "United States", "United Kingdom", "Canada", "Australia", "Germany", "France" };
            var options = new List<string> { "Automatic (" + Holidays.AutoRegion + ")" };
            options.AddRange(names);
            int at = Array.IndexOf(Holidays.Regions, (SetCfg.Get("island-calendar-region") ?? "").ToUpperInvariant()) + 1;
            PickerRow(card, "Holiday region", options.ToArray(), at, n => { SetCfg.Set("island-calendar-region", n == 0 ? null : Holidays.Regions[n - 1], false); return true; }, "Could not save the region.");
        }
    }
}
