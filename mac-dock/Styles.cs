// Settings > Appearance > Style: the widget style (Default or Clear glass) and the app icon style (IconGlass.cs).
// Both are unset until picked, which is the look MacDock always had, and both switch live with the theme's crossfade.

using System;
using System.Drawing;

namespace MacDock
{
    static class Styles
    {
        public static readonly string[] WidgetNames = { "Default", "Clear" };
        public static readonly string[] IconNames = { "Default", "Dark", "Clear", "Tinted" };
        public static readonly string[] TintNames = { "Blue", "Purple", "Pink", "Red", "Orange", "Yellow", "Green", "Graphite" };
        static readonly string[] TintHex = { "0A84FF", "BF5AF2", "FF375F", "FF453A", "FF9F0A", "FFD60A", "30D158", "98989D" };
        static int widget = -1;

        public static bool ClearWidgets
        {
            get
            {
                if (widget < 0) widget = SetCfg.Get("widget-style") == "clear" ? 1 : 0;
                return widget == 1;
            }
        }

        public static int IconStyle { get { return Math.Max(0, Array.IndexOf(IconNames, Named(SetCfg.Get("icon-style")))); } }
        static string Named(string v) { return string.IsNullOrEmpty(v) ? "Default" : char.ToUpperInvariant(v[0]) + v.Substring(1).ToLowerInvariant(); }

        static string TintValue { get { return (SetCfg.Get("icon-tint") ?? TintHex[0]).Trim().TrimStart('#').ToUpperInvariant(); } }
        public static int TintIndex { get { return Array.IndexOf(TintHex, TintValue); } } // -1: a custom colour
        public static Color Tint
        {
            get
            {
                int v;
                if (!int.TryParse(TintValue, System.Globalization.NumberStyles.HexNumber, null, out v)) v = 0x0A84FF;
                return Color.FromArgb(255, Color.FromArgb(v));
            }
        }

        // At startup, before the first icon is drawn.
        public static void Load() { IconGlass.Use(IconStyle, Tint); }

        public static bool SetWidgetStyle(int i)
        {
            return Change(() => { SetCfg.Set("widget-style", i == 1 ? "clear" : "default", false); widget = i == 1 ? 1 : 0; });
        }

        public static bool SetIconStyle(int i) { return Change(() => { SetCfg.Set("icon-style", IconNames[i].ToLowerInvariant(), false); Load(); }); }
        public static bool SetTint(int i) { return SetTint(ColorTranslator.FromHtml("#" + TintHex[i])); }
        public static bool SetTint(Color c) { return Change(() => { SetCfg.Set("icon-tint", c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2"), false); Load(); }); }

        static bool Change(Action change)
        {
            DockForm dock = DockForm.Instance;
            Action run = () => ThemeFade.Run(() =>
            {
                change();
                MissionControl.IconsChanged();
                DeskWidgets.Restyle();
                Widgets.Restyle();
                if (dock != null) dock.Restyle();
            });
            try { if (dock != null && dock.InvokeRequired) dock.Invoke(run); else run(); return true; }
            catch (Exception ex) { Program.Log(ex); return false; }
        }
    }
}
