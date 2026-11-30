// The Control Center Quick Note tile: opens MacDock's own Quick Note (the island's expanded note, QuickNotesView.cs).

using System.Windows.Forms;

namespace MacDock
{
    sealed partial class IslandForm
    {
        // Waits for the Control Center to close first: its closing hands the keyboard back, which would dismiss the note.
        public static void OpenQuickNoteFromTile()
        {
            var wait = new System.Windows.Forms.Timer { Interval = 250 };
            wait.Tick += (s, e) =>
            {
                wait.Dispose();
                IslandForm f = live;
                if (f == null || f.IsDisposed) return;
                IslandSheet.HandBack = null;
                if (Enabled)
                {
                    sheetOwner = f;
                    f.ClosePanel();
                    IslandSheet.HandBack = f.TakeBack;
                }
                IslandSheet.BackToStack = IslandSheet.HandBack; // there is no stack to go back to
                IslandSheet.Open("note", (int)f.CompactW, IdleH, (int)f.CompactW, IdleH, Ds);
            };
            wait.Start();
        }
    }
}
