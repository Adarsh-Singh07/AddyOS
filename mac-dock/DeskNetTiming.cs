// When the online desktop widgets fetch. Stocks: every 1-5 minutes in the region's market hours
// (Region.cs, Monday to Friday; exchange holidays are not known), hourly otherwise. Mutual fund NAVs: after AMFI publishes, at
// 21:30 and 23:30 IST. Others: their interval. Also once when shown or expanded. Never while the PC is idle,
// locked or without a network; errors back off 1, 2, 4 ... 60 minutes.

using System;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace MacDock
{
    static class NetTiming
    {
        [StructLayout(LayoutKind.Sequential)] struct LastInput { public uint Size, Time; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput i);
        static volatile bool locked;
        // Asked every second per widget, and listing the adapters costs CPU: read once, then follow Windows' change event.
        static volatile bool Online;

        static NetTiming()
        {
            NetworkChange.NetworkAvailabilityChanged += (s, e) => Online = e.IsAvailable;
            Online = NetworkInterface.GetIsNetworkAvailable();
            Microsoft.Win32.SystemEvents.SessionSwitch += (s, e) =>
            {
                if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionLock) locked = true;
                else if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionUnlock) locked = false;
            };
        }

        static bool Away
        {
            get
            {
                var i = new LastInput { Size = 8 };
                return locked || (GetLastInputInfo(ref i) && unchecked((uint)Environment.TickCount - i.Time) > 300000);
            }
        }

        static DateTime India { get { return DateTime.UtcNow.AddMinutes(330); } }

        // "updated": the last good fetch (local time); "tried": the last attempt; "shown": the widget has just appeared.
        public static bool Due(string id, int minutes, DateTime updated, DateTime tried, int fails, bool shown)
        {
            if (Away || !Online) return false;
            DateTime now = DateTime.Now;
            if (fails > 0) return (now - tried).TotalMinutes >= Math.Min(60, 1 << Math.Min(6, fails - 1));
            if (updated == default(DateTime)) return true;
            double age = (now - updated).TotalMinutes;
            if (id == "funds")
            {
                if (shown) return age >= 30;
                DateTime t = India, slot = t.Date.AddHours(23.5);
                if (t < slot) slot = t.Date.AddHours(21.5);
                if (t < slot) slot = t.Date.AddDays(-1).AddHours(23.5);
                return updated.ToUniversalTime().AddMinutes(330) < slot;
            }
            if (shown) return age >= 1;
            if (id == "stocks") return age >= (UserRegion.MarketOpen(DateTime.UtcNow) ? Math.Max(1, Math.Min(5, minutes)) : 60);
            return age >= minutes;
        }
    }
}
