// The macOS Control Center controls that map onto a Windows feature: accessibility, hearing, timer, calculator, note.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace MacDock
{
    static partial class Panels
    {
        // Windows' accessibility tools: tile id, name, glyph, process that means "on", and how to switch it.
        sealed class AccessTool
        {
            public string Id, Name, Glyph, Process;
            public Action Toggle;
        }

        static readonly AccessTool[] AccessTools =
        {
            new AccessTool { Id = "magnifier", Name = "Magnifier", Glyph = "magnifier", Process = "Magnify", Toggle = () =>
                WinUtil.Combo(WinUtil.VK_LWIN, Running("Magnify") ? (byte)0x1B : (byte)0xBB) }, // Win+Esc closes, Win+Plus opens
            new AccessTool { Id = "narrator", Name = "Narrator", Glyph = "narrator", Process = "Narrator", Toggle = () =>
                WinUtil.Combo(WinUtil.VK_LWIN, WinUtil.VK_CONTROL, 0x0D) },
            new AccessTool { Id = "captions", Name = "Live Captions", Glyph = "captions", Process = "LiveCaptions", Toggle = () =>
                WinUtil.Combo(WinUtil.VK_LWIN, WinUtil.VK_CONTROL, (byte)'L') },
            // Voice Access has no shortcut: the tile starts it, and it is closed from its own bar.
            new AccessTool { Id = "voice", Name = "Voice Access", Glyph = "voiceaccess", Process = "VoiceAccess", Toggle = () => Open("VoiceAccess.exe")() },
            new AccessTool { Id = "osk", Name = "On-Screen Keyboard", Glyph = "osk", Process = "osk", Toggle = () =>
                WinUtil.Combo(WinUtil.VK_LWIN, WinUtil.VK_CONTROL, (byte)'O') }
        };

        static bool Running(string process)
        {
            Process[] found = Process.GetProcessesByName(process);
            foreach (Process p in found) p.Dispose();
            return found.Length > 0;
        }

        static PanelRow AccessTile(AccessTool tool)
        {
            bool on = Running(tool.Process);
            PanelRow tile = PanelRow.Tile(tool.Name, on ? "On" : "Off", tool.Glyph, on, true, null);
            tile.KeepOpen = true;
            tile.Click = () =>
            {
                tool.Toggle();
                if (tool.Id == "voice") tile.Active = true; else tile.Active = !tile.Active;
                tile.Sub = tile.Active ? "On" : "Off";
            };
            return tile;
        }

        static void AddExtraTiles(List<CcTile> l)
        {
            foreach (AccessTool each in AccessTools)
            {
                AccessTool tool = each;
                l.Add(new CcTile { Id = tool.Id, Build = s => new[] { AccessTile(tool) } });
            }
            Action<string, string, Action> add = (id, title, click) =>
                l.Add(new CcTile { Id = id, Build = s => new[] { PanelRow.Tile(title, "", id, false, false, click) } });
            add("iphone", "iPhone Share", () => PhoneShareWindow.Open(null));
            add("accessibility", "Accessibility", Go("accessibility"));
            add("hearing", "Hearing", Go("hearing"));
            add("timer", "Timer", Open("ms-clock:"));
            add("calculator", "Calculator", Open("calc.exe"));
            add("quicknote", "Quick Note", IslandForm.OpenQuickNoteFromTile);
        }

        // Accessibility Shortcuts: every tool with its state, as one list.
        static List<PanelRow> AccessibilityRows()
        {
            var rows = new List<PanelRow> { PanelRow.Title("Accessibility Shortcuts") };
            foreach (AccessTool tool in AccessTools)
            {
                bool on = Running(tool.Process);
                rows.Add(PanelRow.Item(tool.Name, on ? "On" : "", on, tool.Toggle));
            }
            rows.Add(PanelRow.Separator());
            rows.Add(PanelRow.Button("Accessibility Settings...", Open("ms-settings:easeofaccess")));
            return rows;
        }

        static List<PanelRow> HearingRows()
        {
            bool on = Running("LiveCaptions");
            AccessTool captions = Array.Find(AccessTools, t => t.Id == "captions");
            return new List<PanelRow>
            {
                PanelRow.Title("Hearing"),
                PanelRow.Item("Live Captions", on ? "On" : "", on, captions.Toggle),
                PanelRow.Separator(),
                PanelRow.Button("Mono Audio Settings...", Open("ms-settings:easeofaccess-audio")),
                PanelRow.Button("Hearing Devices...", Open("ms-settings:easeofaccess-hearingaids"))
            };
        }
    }

    static partial class CcGlyphs
    {
        static bool PaintExtra(Graphics g, string name, SolidBrush b, Pen p)
        {
            switch (name)
            {
                case "accessibility": // accessibility: a figure with open arms in a ring
                    p.Width = 1.6f;
                    g.DrawEllipse(p, -10f, -10f, 20f, 20f);
                    g.FillEllipse(b, -1.7f, -7.2f, 3.4f, 3.4f);
                    p.Width = 1.7f;
                    g.DrawLine(p, -5.6f, -2.4f, 5.6f, -2.4f);
                    g.DrawLine(p, 0, -2.2f, 0, 1.8f);
                    g.DrawLines(p, Pts(-3.2f, 6.8f, 0, 1.6f, 3.2f, 6.8f));
                    return true;
                case "magnifier": // plus.magnifyingglass
                    p.Width = 2f;
                    g.DrawEllipse(p, -9.2f, -9.2f, 14.4f, 14.4f);
                    g.DrawLine(p, -5.4f, -2f, 1.4f, -2f);
                    g.DrawLine(p, -2f, -5.4f, -2f, 1.4f);
                    p.Width = 2.6f;
                    g.DrawLine(p, 3.6f, 3.6f, 9.2f, 9.2f);
                    return true;
                case "narrator": // voiceover: a speaking head inside a rounded square
                    p.Width = 1.7f;
                    using (GraphicsPath box = Round(-10f, -10f, 20f, 20f, 5f)) g.DrawPath(p, box);
                    g.FillEllipse(b, -5.6f, -5.2f, 5.2f, 5.2f);
                    using (GraphicsPath body = Round(-7f, 1.2f, 8f, 5.6f, 2.6f)) g.FillPath(b, body);
                    Arc(g, p, -0.4f, -1.4f, 4f, -45, 90);
                    Arc(g, p, -0.4f, -1.4f, 7f, -42, 84);
                    return true;
                case "captions": // captions.bubble
                    p.Width = 1.8f;
                    using (GraphicsPath box = Round(-10.5f, -8.5f, 21f, 15f, 3.6f)) g.DrawPath(p, box);
                    g.DrawLines(p, Pts(-5.5f, 6.8f, -5.5f, 10f, -1.8f, 6.8f));
                    g.DrawLine(p, -6.4f, -3.4f, -1.6f, -3.4f);
                    g.DrawLine(p, 2f, -3.4f, 6.4f, -3.4f);
                    g.DrawLine(p, -6.4f, 1.4f, 2.4f, 1.4f);
                    g.DrawLine(p, 5.8f, 1.4f, 6.4f, 1.4f);
                    return true;
                case "voiceaccess": // mic.fill
                    using (GraphicsPath capsule = Round(-3.8f, -10.4f, 7.6f, 13.6f, 3.8f)) g.FillPath(b, capsule);
                    p.Width = 1.8f;
                    Arc(g, p, 0, -0.8f, 7f, 0, 180);
                    g.DrawLine(p, 0, 6.2f, 0, 9.6f);
                    g.DrawLine(p, -3.8f, 9.6f, 3.8f, 9.6f);
                    return true;
                case "osk": // keyboard
                    p.Width = 1.6f;
                    using (GraphicsPath box = Round(-11f, -7f, 22f, 14f, 3f)) g.DrawPath(p, box);
                    for (int row = 0; row < 2; row++)
                        for (int i = 0; i < 5; i++) g.FillEllipse(b, -8.4f + i * 3.8f, -4.4f + row * 3.4f, 1.8f, 1.8f);
                    g.DrawLine(p, -5f, 3.8f, 5f, 3.8f);
                    return true;
                case "hearing": // ear
                    p.Width = 1.9f;
                    using (var ear = new GraphicsPath())
                    {
                        ear.AddArc(-7.4f, -10f, 14.8f, 14.8f, 180, 215);
                        ear.AddBezier(5.4f, 1f, 2.4f, 4.4f, 3.8f, 9.8f, -1.2f, 9.8f);
                        ear.AddBezier(-1.2f, 9.8f, -3.6f, 9.8f, -5f, 8.2f, -5.2f, 6.4f);
                        g.DrawPath(p, ear);
                    }
                    Arc(g, p, 0, -2.6f, 3.6f, 180, 200);
                    g.DrawLine(p, 3.4f, -1.4f, 0.2f, 2.2f);
                    return true;
                case "iphone": // iphone
                    p.Width = 1.8f;
                    using (GraphicsPath phone = Round(-6.4f, -10.5f, 12.8f, 21f, 3.6f)) g.DrawPath(p, phone);
                    g.DrawLine(p, -1.8f, -7.4f, 1.8f, -7.4f);
                    return true;
                case "calculator": //plus.forwardslash.minus on a calculator body
                    p.Width = 1.7f;
                    using (GraphicsPath box = Round(-8f, -10.5f, 16f, 21f, 3.4f)) g.DrawPath(p, box);
                    using (GraphicsPath screen = Round(-4.8f, -7.4f, 9.6f, 4.6f, 1.2f)) g.FillPath(b, screen);
                    for (int row = 0; row < 3; row++)
                        for (int i = 0; i < 3; i++) g.FillEllipse(b, -4.9f + i * 3.8f, -0.4f + row * 3.4f, 2.2f, 2.2f);
                    return true;
                case "quicknote": // note.text
                    p.Width = 1.8f;
                    using (GraphicsPath box = Round(-9f, -10f, 18f, 20f, 4f)) g.DrawPath(p, box);
                    for (int i = 0; i < 3; i++) g.DrawLine(p, -4.6f, -4.4f + i * 4.4f, i == 2 ? 1.4f : 4.6f, -4.4f + i * 4.4f);
                    return true;
                default:
                    return PaintFocus(g, name, b, p);
            }
        }
    }
}
