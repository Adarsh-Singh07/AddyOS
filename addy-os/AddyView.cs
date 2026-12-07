// Addy's island card, opening it, offline voice input (Windows' own recogniser, listening only after a click) and the
// test hook. The look and motion are in AddyPanel.cs and AddyOrb.cs.
// Settings (dock.txt): island-addy, hotkey-island-addy.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace AddyOS
{
    sealed partial class IslandForm
    {
        static bool AddyOn { get { return SetCfg.GetBool("island-addy", true); } }

        void RegisterAddyCard()
        {
            More("addy", 21, () => AddyOn, DrawAddyCard);
            IslandSheet.Register("addy", () => new AddyView());
            var warm = new System.Windows.Forms.Timer { Interval = 9000 };
            warm.Tick += (s, e) =>
            {
                if (IslandSheet.IsOpen || moving) return; // not while something is animating: try again later
                warm.Dispose();
                if (!AddyOn) return;
                var w = System.Diagnostics.Stopwatch.StartNew();
                try { sheetOwner = this; IslandSheet.Prewarm("addy", (int)CompactW, IdleH, Ds); }
                catch (Exception ex) { Program.Log("Addy prewarm: " + ex.Message); }
                Program.Log("Addy prewarm " + w.ElapsedMilliseconds + " ms");
            };
            warm.Start();
        }

        void DrawAddyCard(IslandCardContext c, RectangleF r)
        {
            float s = c.Scale, d = 50 * s;
            AddyOrb.Draw(c.G, r.Left + 22 + d / 2, r.Top + r.Height / 2, d, 1.3, 0, c.Alpha);
            float x = r.Left + 36 + d;
            CardText(c, AddyMemory.AssistantName, bodyFont, Color.White, x, r.Top + 24 * s, r.Right - x - 16, 22 * s);
            CardText(c, AddyWake.IsListening ? "Say \"" + AddyMemory.WakePhrase + "\" or tap" : "Ask or give a command", bodyFont, Secondary, x, r.Top + 46 * s, r.Right - x - 16, 22 * s);
            ExpandTap("addy", r);
        }

        // From the menu bar icon, Dock icon, wake word, or shortcut: the open stack or the idle pill grows into Addy.
        public static IslandSheet OpenAddy(bool startLive = false, string source = "unknown")
        {
            IslandForm f = live;
            if (f == null || f.IsDisposed || !AddyOn) return null;
            Program.Log("OpenAddy(source=" + source + ", live=" + startLive + ")");
            f.EnsureCards();
            sheetOwner = f;
            bool island = Enabled && !Fullscreen.Active;
            bool expanded = island && f.mode == Mode.Panel;
            int w = island ? (int)f.springW.Value : (int)f.CompactW, h = island ? (int)f.springH.Value : IdleH;
            if (island) f.ClosePanel();
            IslandSheet.HandBack = island ? (Action)f.TakeBack : null;
            IslandSheet.BackToStack = expanded ? (Action)(() => f.ReturnToStack("addy", w, h)) : IslandSheet.HandBack;
            IslandSheet sheet = IslandSheet.Open("addy", w, h, (int)f.CompactW, IdleH, Ds);
            f.Wake();
            if (startLive && sheet != null)
            {
                var view = sheet.View as AddyView;
                if (view != null) view.BeginLiveVoice();
            }
            return sheet;
        }

        void AddyChatTest(AddyView view, string[] asks)
        {
            AddyTalk.Clear();
            int at = 0;
            var t = new System.Windows.Forms.Timer { Interval = 1500 };
            t.Tick += (s, e) =>
            {
                if (at < asks.Length) { view.Submit(asks[at++]); return; }
                if (at++ < asks.Length + 2) return;
                t.Dispose(); AddyTalk.Clear(); IslandSheet.TestEscape(); IslandSheet.TestMode = false;
            };
            view.Submit(asks[at++]);
            t.Start();
        }

        // Test hook ("addy" or "addy:<request>" in scratch\island.trigger): opens without taking the keyboard,
        // saves scratch\addy.png after a moment and closes.
        void AddyTest(string request)
        {
            IslandSheet.TestMode = true;
            IslandSheet sheet = OpenAddy(false, "test-hook");
            if (sheet == null) { IslandSheet.TestMode = false; return; }
            var view = sheet.View as AddyView;
            if (view != null && request.StartsWith("~chat ")) { AddyChatTest(view, request.Substring(6).Split('|')); return; }
            bool demo = request.StartsWith("~demo "); // listens, then asks, then leaves: the whole motion
            if (view != null && request.Length > 0) view.Submit(demo ? "~listen" : request);
            if (demo && view != null)
            {
                var ask = new System.Windows.Forms.Timer { Interval = 1800 };
                ask.Tick += (s, e) => { ask.Dispose(); view.Submit(request.Substring(6)); };
                ask.Start();
            }
            var t = new System.Windows.Forms.Timer { Interval = demo ? 5400 : 3500 };
            t.Tick += (s, e) =>
            {
                t.Dispose();
                try { IslandSheet.TestPicture(Path.Combine(DemoDir, "addy.png")); IslandSheet.TestEscape(); }
                catch (Exception ex) { Program.Log(ex); }
                IslandSheet.TestMode = false;
            };
            t.Start();
        }
    }
}
