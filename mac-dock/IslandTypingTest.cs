// Test ("typing" in scratch\island.trigger): posts real character and key messages to each text field's window, reads
// the field back and saves a picture. Nothing is submitted or saved; no input goes to other windows.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class IslandForm
    {
        [DllImport("user32.dll", EntryPoint = "PostMessageW")] static extern bool PostKey(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        System.Windows.Forms.Timer typingTimer;
        int typingStep;
        string typingReport;
        const string TypingWant = "bX"; // abc, Left, X, End, Backspace, Home, Delete

        static void PostTyping(IntPtr w)
        {
            Action<char> ch = c => PostKey(w, 0x0102, (IntPtr)c, (IntPtr)1);
            Action<Keys> key = k => PostKey(w, 0x0100, (IntPtr)(int)k, (IntPtr)1);
            ch('a'); ch('b'); ch('c'); key(Keys.Left); ch('X'); key(Keys.End); key(Keys.Back); key(Keys.Home); key(Keys.Delete);
        }

        void StartTypingTest()
        {
            if (typingTimer != null && typingTimer.Enabled) return;
            typingStep = 0; typingReport = "";
            IslandSheet.TestMode = true;
            if (typingTimer == null) { typingTimer = new System.Windows.Forms.Timer { Interval = 900 }; typingTimer.Tick += (s, e) => TypingTestTick(); }
            typingTimer.Start();
        }

        void TypingTestTick()
        {
            string[] ids = { "reminders", "countdown", "translate", "search", "ai-apps", "newevent" };
            try
            {
                int step = typingStep++;
                int i = step / 3, part = step % 3;
                if (i < ids.Length)
                {
                    if (part == 0)
                    {
                        if (ids[i] == "newevent") IslandSheet.TestOpen(new EventEditView(new CalendarView(), DateTime.Today), (int)CompactW, IdleH, Ds);
                        else { sheetOwner = this; IslandSheet.HandBack = TakeBack; IslandSheet.Open(ids[i], (int)CompactW, IdleH, (int)CompactW, IdleH, Ds); }
                    }
                    else if (part == 1) { if (IslandSheet.IsOpen) PostTyping(IslandSheet.TestHandle); }
                    else
                    {
                        string got = IslandSheet.TestTyped();
                        // the assistant box keeps its text between openings, so it may start with what was there
                        typingReport += "; " + ids[i] + "=" + (got != null && (got == TypingWant || ids[i] == "ai-apps" && got.EndsWith("X")) ? "ok" : "FAIL(" + (got ?? "closed") + ")");
                        IslandSheet.TestPicture(Path.Combine(DemoDir, "typing-" + ids[i] + ".png"));
                        IslandSheet.TestEscape();
                    }
                    return;
                }
                int k = step - ids.Length * 3;
                if (k == 0) { SelectTab(0); mode = Mode.Panel; lastHover = DateTime.Now.AddSeconds(30); Wake(); return; }
                lastHover = DateTime.Now.AddSeconds(30);
                if (k == 2) { demo = true; EnterEdit(); return; }
                if (k == 4) { if (editing) OpenGallery(); return; }
                if (k == 6) { PostTyping(Handle); return; }
                if (k < 8) return;
                if (k == 8)
                {
                    typingReport += "; add-widgets search=" + (editing && gallery && query == TypingWant ? "ok" : "FAIL(editing " + editing + ", picker " + gallery + ", text '" + query + "')");
                    query = "we"; searchInput.Sync(query); FilterGallery(); StartFrames(); return;
                }
                if (k == 9) { DemoShot("typing-picker"); return; }
                if (editing) ExitEdit();
                demo = false;
                TypingTestEnd();
            }
            catch (Exception ex) { typingReport += "; error " + ex.Message; demo = false; TypingTestEnd(); }
        }

        void TypingTestEnd()
        {
            typingTimer.Stop();
            IslandSheet.TestMode = false;
            Program.Log("Island typing test: " + typingReport);
            mode = Mode.Idle; lastHover = DateTime.MinValue; Wake();
        }
    }
}
