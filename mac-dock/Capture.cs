// One-click screenshot for the menu bar and Control Center, and the small pop-up label. Recording is Rec.cs.

using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace MacDock
{
    static partial class ScreenCapture
    {
        // Four independent toggles. Each defaults to the legacy shared @capture-buttons value so existing users see no change.
        static bool Flag(string key) { return SetCfg.GetBool(key, SetCfg.GetBool("capture-buttons", true)); }
        public static bool BarShot { get { return Flag("capture-bar-shot"); } set { SetCfg.SetBool("capture-bar-shot", value); } }
        public static bool BarRec { get { return Flag("capture-bar-rec"); } set { SetCfg.SetBool("capture-bar-rec", value); } }
        public static bool TileShot { get { return Flag("capture-tile-shot"); } set { SetCfg.SetBool("capture-tile-shot", value); } }
        public static bool TileRec { get { return Flag("capture-tile-rec"); } set { SetCfg.SetBool("capture-tile-rec", value); } }

        // Menu bar and Control Center button: whole desktop (see ScreenCapture.cs).
        public static void Screenshot()
        {
            var t = new System.Windows.Forms.Timer { Interval = 350 }; // let the clicked panel leave the screen first
            t.Tick += (s, e) => { t.Dispose(); Take(ShotKind.Full, 0, true); };
            t.Start();
        }

        // Short message as a notification banner at the top right (UpdateToast.cs). Safe from any thread.
        internal static void Toast(string text)
        {
            string title = text.Contains("Recycle Bin") ? "Recycle Bin" : text.StartsWith("Record") ? "Screen Recording"
                : text.StartsWith("Screenshot") ? "Screenshot" : "MacDock";
            UpdateToast.Notify(title, text);
        }
    }
}
