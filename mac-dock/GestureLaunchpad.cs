// Lets a touchpad gesture drive Launchpad's open and close animation with the fingers.

using System;

namespace MacDock
{
    sealed partial class MissionControl
    {
        bool fingerDriven;
        double fingerProg;
        int fingerAt;

        public static void GestureBegin(bool opening)
        {
            if (opening) { if (IsOpen) return; Toggle(true); }
            if (!IsOpen) return;
            current.fingerDriven = true; current.fingerAt = Environment.TickCount;
            current.fingerProg = opening ? 0 : current.prog;
        }

        // shown: 0 hidden .. 1 fully open.
        public static void GestureDrive(double shown)
        {
            if (!IsOpen || !current.fingerDriven) return;
            // The inverse of the opening fade's ease-out, so what is on screen moves evenly with the fingers.
            current.fingerProg = 1 - Math.Pow(1 - Math.Max(0, Math.Min(1, shown)), 1.0 / 3);
            current.fingerAt = Environment.TickCount;
            current.Kick();
        }

        public static void GestureEnd(bool open)
        {
            if (!IsOpen) return;
            current.fingerDriven = false;
            if (open) current.Kick(); else current.BeginClose();
        }

        // Called by Step: the frame's progress while fingers hold it. A silent touchpad lets go after 1.5 s.
        bool FingerStep()
        {
            if (!fingerDriven || closing) return false;
            if (Environment.TickCount - fingerAt > 1500) { fingerDriven = false; return false; }
            if (pendingShot == null && blurTask == null || prog > 0) prog = fingerProg;
            return true;
        }
    }
}
