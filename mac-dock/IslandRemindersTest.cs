// Test ("reminders" in scratch\island.trigger): a stand-in reminder comes due, is ticked on the card through the
// island's own mouse handlers, and another is typed into the expanded list and deleted. Pictures of the screen go to
// scratch\reminders-*.png. No input is sent to Windows; both stand-ins are removed at the end.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class IslandForm
    {
        System.Windows.Forms.Timer remTest;

        void StartRemindersTest()
        {
            var due = IslandNotes.Add(new IslandNote { Text = "Reminder test", Due = DateTime.Now });
            RemindersView view = null;
            int step = 0;
            remTest = new System.Windows.Forms.Timer { Interval = 500 };
            remTest.Tick += (s, e) =>
            {
                try
                {
                    step++;
                    if (mode == Mode.Panel) lastHover = DateTime.Now.AddSeconds(3);
                    if (step == 5) { RemShot("peek"); Program.Log("Reminders test: due alerted " + due.Alerted + ", mode " + mode); }
                    if (step == 18)
                    {
                        due.Due = new DateTime(2000, 1, 1, 9, 0, 0); // first on the card
                        SelectTab(0); mode = Mode.Panel; lastHover = DateTime.Now.AddSeconds(30); Wake();
                    }
                    if (step == 20)
                    {
                        int row = IslandStackRows.RowOf("reminders"), i = -1;
                        OnRow(row, () => { i = IslandStack.Shown().FindIndex(c => c.Id == "reminders"); if (i >= 0) { stackId = "reminders"; stackPos.Snap(i); } return true; });
                        Program.Log("Reminders test: card index " + i + " row " + row);
                        Wake();
                    }
                    if (step == 23)
                    {
                        RemShot("card");
                        float us = IslandCfg.Scale;
                        foreach (Hit h in hits)
                        {
                            if (h.Expands != null || h.Rect.Width < 30 || h.Rect.Width > 50 || h.Rect.Height < 30 || h.Rect.Height > 45) continue;
                            var at = new MouseEventArgs(MouseButtons.Left, 1, (int)((h.Rect.Left + h.Rect.Width / 2) * us), (int)((h.Rect.Top + h.Rect.Height / 2) * us), 0);
                             OnMouseDown(at); OnMouseUp(at);
                            break;
                        }
                        Program.Log("Reminders test: ticked by click " + due.Done);
                    }
                    if (step == 24) RemShot("ticked");
                    if (step == 28) { RemShot("after"); Program.Log("Reminders test: left the list " + !IslandNotes.Listed().Contains(due)); }
                    if (step == 29)
                    {
                        int w = (int)springW.Value, h = (int)springH.Value;
                        sheetOwner = this; ClosePanel();
                        IslandSheet.HandBack = TakeBack; IslandSheet.BackToStack = () => ReturnToStack("reminders", w, h);
                        IslandSheet.TestMode = true;
                        view = new RemindersView();
                        IslandSheet.TestOpen(view, (int)CompactW, IdleH, Ds);
                    }
                    if (step == 32)
                    {
                        foreach (char ch in "Typed test in 2 hours") view.Typed(ch);
                        view.Key(Keys.Return);
                        Program.Log("Reminders test: added " + (IslandNotes.All.Find(n => n.Text == "Typed test" && n.Due > DateTime.Now) != null));
                    }
                    if (step == 35) RemShot("sheet");
                    if (step >= 36)
                    {
                        remTest.Stop();
                        RemindersTestClean(due);
                        IslandSheet.TestBack(); IslandSheet.TestMode = false;
                        mode = Mode.Idle; lastHover = DateTime.MinValue; Wake();
                        Program.Log("Reminders test: finished, " + IslandNotes.Count + " open reminders");
                    }
                }
                catch (Exception ex) { remTest.Stop(); RemindersTestClean(due); IslandSheet.TestMode = false; Program.Log("Reminders test: " + ex); }
            };
            remTest.Start();
        }

        static void RemindersTestClean(IslandNote due)
        {
            IslandNotes.Remove(due);
            var typed = IslandNotes.All.Find(n => n.Text == "Typed test");
            if (typed != null) IslandNotes.Remove(typed);
        }

        // The top middle of the island's screen, as shown.
        void RemShot(string name)
        {
            Rectangle screen = Screen.FromControl(this).Bounds;
            int w = Math.Min(screen.Width, 760), h = Math.Min(screen.Height, 760);
            using (var b = new Bitmap(w, h))
            {
                using (Graphics g = Graphics.FromImage(b)) g.CopyFromScreen(screen.Left + (screen.Width - w) / 2, screen.Top, 0, 0, b.Size);
                b.Save(Path.Combine(DemoDir, "reminders-" + name + ".png"), ImageFormat.Png);
            }
        }
    }
}
