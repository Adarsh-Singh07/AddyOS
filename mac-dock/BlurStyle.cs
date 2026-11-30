// "Blur style" setting (@blur-style): Windows' live blur behind every glass surface (the default, see LiveBlur), or
// MacDock's older custom glass (a blurred snapshot taken when a panel opens).

using System;
using Microsoft.Win32;

namespace MacDock
{
    static class BlurStyle
    {
        public static readonly string[] Options = { "Custom glass", "Live blur" };

        // Unset means live blur: only an explicit choice of the custom glass keeps it.
        public static int Index { get { return SetCfg.Get("blur-style") == "custom" ? 0 : 1; } }

        public static bool Set(int index)
        {
            SetCfg.Set("blur-style", index == 1 ? "native" : "custom", false);
            return true;
        }

        // False when Windows' "Transparency effects" is off: the live blur would only be a flat fill then.
        public static bool Native { get { return Index == 1 && Transparency() && LiveBlur.Supported; } }

        static bool transparent = true, read; static int readAt;
        static bool Transparency() // asked on every animation frame: the registry is read at most every 2 s
        {
            int now = Environment.TickCount;
            if (read && unchecked(now - readAt) < 2000) return transparent;
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object v = k == null ? null : k.GetValue("EnableTransparency");
                    transparent = !(v is int) || (int)v != 0;
                }
            }
            catch { transparent = false; }
            read = true; readAt = now;
            return transparent;
        }
    }
}
