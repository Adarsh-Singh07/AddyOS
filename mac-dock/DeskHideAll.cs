// Hide Widgets / Show Widgets: one switch over every desktop widget. Nothing about the widgets themselves is changed or
// saved; only "desktop-widgets-hidden" is kept, so the choice survives a restart. Hidden widgets draw and fetch nothing.

using System;
using System.Windows.Forms;

namespace MacDock
{
    static partial class DeskWidgets
    {
        static bool? hiddenAll;
        public static bool Hidden
        {
            get { if (hiddenAll == null) hiddenAll = SetCfg.GetBool("desktop-widgets-hidden", false); return hiddenAll.Value; }
        }
        public static string HideLabel { get { return Hidden ? "Show Widgets" : "Hide Widgets"; } }

        public static void SetHidden(bool on)
        {
            try
            {
                if (Hidden == on) return;
                hiddenAll = on;
                SetCfg.SetBool("desktop-widgets-hidden", on);
                if (file == null) { Begin(); return; } // opened in the wanted state
                if (on) { DeskExpand.Shut(); DeskStackEdit.Shut(); if (DeskEditMode.On) DeskEditMode.Leave(); }
                foreach (DeskWindow w in windows.ToArray()) w.FadeAll(on);
                Program.Log("Desktop widgets: " + (on ? "hidden" : "shown"));
            }
            catch (Exception ex) { Program.Log("Hide widgets: " + ex); }
        }

        public static MenuEntry HideEntry()
        {
            MenuEntry m = MenuEntry.Item(HideLabel, null, () => SetHidden(!Hidden));
            m.Icon = "hidewidgets";
            return m;
        }
    }

    sealed partial class DeskWindow
    {
        bool away, fading; // hidden (or on the way) by the global switch; the fade is running

        public void FadeAll(bool hide)
        {
            if (IsDisposed || vanishing || surface == null) return;
            EndPaging();
            if (settling) { settling = false; Location = target; }
            if (pressed) { pressed = false; Capture = false; HoldEnd(); }
            Fx.Reset();
            if (!fading) shown = away ? 0 : 1; // a fade turned round midway carries on from where it is
            away = hide;
            if (!hide)
            {
                NetFeed feed = DeskNet.Of(Item.Face().Type);
                if (feed != null) feed.Want(false, true);
                Render();
                if (!Visible) { surface.Present(Handle, Left, Top, 0); Show(); }
                LiveBlur.Set(this, new GlassShape(new System.Drawing.RectangleF(0, 0, Width, Height), DeskArt.Radius * scale));
                DeskWidgets.SettleOne(Handle);
            }
            fading = true;
            if (Motion.Reduced) { shown = hide ? 0 : 1; FadeFrame(0); return; }
            clock.Reset(); frames.Start();
        }

        void FadeFrame(double dt)
        {
            shown = Math.Max(0, Math.Min(1, shown + (away ? -dt : dt) / 0.22));
            double t = shown * shown * (3 - 2 * shown); // ease in and out, never past the ends
            surface.Present(Handle, Left, Top, (byte)(255 * t));
            if (shown != (away ? 0 : 1)) return;
            fading = false; frames.Stop();
            if (away) Hide(); else Push();
        }
    }
}
