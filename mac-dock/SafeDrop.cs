using System;
using System.Threading;
using System.Windows.Forms;

namespace MacDock
{
    // Turns a window into a drop target without ever throwing. A plain "AllowDrop = true" registers inside the window's
    // creation message, so a failure there raises the .NET "Unhandled exception: DragDrop registration did not succeed" dialog.
    static class SafeDrop
    {
        public static void Attach(Control c)
        {
            c.HandleCreated += (s, e) => Enable(c);
            // Drop the flag with the handle, so a re-created window registers here (guarded) and not inside WinForms.
            c.HandleDestroyed += (s, e) => { try { c.AllowDrop = false; } catch (Exception ex) { Program.Log(ex); } };
            if (c.IsHandleCreated) Enable(c);
        }

        static void Enable(Control c)
        {
            try
            {
                if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA) { Program.Log("DROP off for " + c.GetType().Name + ": thread is not STA " + Environment.StackTrace); return; }
                c.AllowDrop = true;
            }
            catch (Exception ex) { Program.Log("DROP registration failed for " + c.GetType().Name + ": " + ex); }
        }
    }
}
