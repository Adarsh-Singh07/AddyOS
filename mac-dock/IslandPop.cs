// Opened from the menu bar bell, the Island opens and closes like the other panels (PopAnim: fade, slight zoom, short
// slide) instead of morphing: the panel is drawn once at full size, then only that picture is rescaled each refresh.

using System;
using System.Drawing;

namespace MacDock
{
    sealed partial class IslandForm
    {
        bool popPending, popping, popShown, popClosing, bellOpen;
        double popT;
        Surface popSurface;

        void StartPop()
        {
            popPending = false;
            if (mode != Mode.Panel) return;
            if (hubMode != mode) CheckHub();
            OpenOnAlerts();
            WatchTabs();
            targetW = 420; targetH = PanelHeight();
            springW.Snap(targetW); springH.Snap(targetH);
            DropContentCache();
            prevDirty = Rectangle.Empty; landed = false;
            noPresent = true;
            try { Redraw(); } finally { noPresent = false; }
            popping = true; popShown = false; popClosing = false; popT = 0; bellOpen = true;
            clock.Reset();
            StartFrames();
        }

        // The panel the bell opened is going away: the surface still holds it, so only that picture fades and shrinks.
        void StartPopClose()
        {
            popping = true; popShown = false; popClosing = true; popT = 0;
            clock.Reset();
            StartFrames();
        }

        void StepPop()
        {
            popT += vd.Frame(clock.Next()) * 1000;
            double t = Math.Min(1, popT / (popClosing ? PopAnim.CloseMs : PopAnim.OpenMs));
            float a = (float)(popClosing ? 1 - t : 1 - Math.Pow(1 - t, 3));
            bool turned = popClosing ? mode == Mode.Panel : mode != Mode.Panel; // reopened, or closed while opening
            if (turned || surface == null || (popClosing ? a < 0.04f : t >= 1)) { EndPop(); return; }
            PopAnim.Touch();
            long at = System.Diagnostics.Stopwatch.GetTimestamp();
            float scale = PopAnim.Scale(a, popClosing), lift = PopAnim.Slide * (1 - a), us = IslandCfg.Scale;
            if (popSurface == null) popSurface = IslandCfg.NewSurface(WinW, WinH);
            float ox = CanvasW / 2f * us, oy = TopY * us;
            Rectangle area = Rectangle.Ceiling(new RectangleF(((CanvasW - (float)curW) / 2f - 14) * us, 0, ((float)curW + 28) * us, ((float)curH + TopY + 30) * us));
            // Glass transparency goes into the full-size picture once, not onto every rescaled frame (popSurface.GlassBase stays 0).
            if (!popShown) surface.Prepare(area);
            popSurface.ScaleFrom(surface.Bitmap, scale, ox, oy, lift, area);
            LiveBlur.Transform(this, scale, ox, oy, -lift);
            if (popShown) popSurface.Present(Handle, Left, Top, (byte)Math.Round(a * 255), area);
            else popSurface.Present(Handle, Left, Top, (byte)Math.Round(a * 255));
            popShown = true;
            if (perf != null) perf.Frame(at);
        }

        void EndPop()
        {
            bool closed = popClosing && mode != Mode.Panel;
            popping = popClosing = false;
            LiveBlur.Transform(this, 1, 0, 0, 0);
            if (popSurface != null) { popSurface.Dispose(); popSurface = null; }
            prevDirty = Rectangle.Empty; wasBusy = false;
            if (closed)
            {   // straight to the resting pill: no morph after the fade
                targetW = CompactW; targetH = IdleH;
                springW.Snap(targetW); springH.Snap(targetH);
                DropContentCache(); landed = false;
                if (mode == Mode.Idle) Redraw();
            }
            else if (surface != null) surface.Present(Handle, Left, Top, 255);
            if (perf != null) { perf.Frame(0); perf.End(vsyncDt); perf = null; }
        }
    }
}
