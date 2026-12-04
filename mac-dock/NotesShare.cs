// The Notes app's Share menu (as in macOS Notes): the whole note, or the selected text. Nothing is ever sent by
// MacDock itself: mail opens as a draft and the Windows share sheet asks where it goes.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Printing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class NotesApp
    {
        void ShareMenu(Point screen)
        {
            if (editor == null) return;
            bool part;
            RichText doc = editor.Shared(out part);
            string plain = NoteExport.Plain(doc), title = NoteExport.Title(doc);
            bool some = doc.Text.Trim().Length > 0;
            string[] links = Regex.Matches(doc.Text, @"https?://[^\s<>""]+").Cast<Match>().Select(m => m.Value.TrimEnd('.', ',', ';', ':', ')', ']', '!', '?')).Distinct().ToArray();
            Func<string, string, Action, MenuEntry> row = (text, icon, run) => { MenuEntry m = Row(text, some ? () => Shared_(run) : (Action)null); m.Icon = icon; return m; };

            var list = new List<MenuEntry> { row(part ? "Copy Selection" : "Copy Note", "doc.on.doc", () => Clipboard.SetText(plain)) };
            if (links.Length > 0) list.Add(row(links.Length == 1 ? "Copy Link" : "Copy Links", "link", () => Clipboard.SetText(string.Join("\r\n", links))));
            list.Add(MenuEntry.Sep());
            list.Add(row("Mail", "envelope", () => Mail(title, plain)));
            if (ShareSheet.On) list.Add(row("Messages, Nearby Share…", "square.and.arrow.up", () => ShareSheet.ShowText(this, title, plain, Tell)));
            list.Add(MenuEntry.Sep());
            list.Add(row("Export as Markdown…", "doc", () => Export(title, "Markdown|*.md", path => File.WriteAllText(path, NoteExport.Markdown(doc), new UTF8Encoding(false)))));
            list.Add(row("Export as Plain Text…", "doc", () => Export(title, "Plain Text|*.txt", path => File.WriteAllText(path, plain, new UTF8Encoding(true)))));
            list.Add(row("Export as PDF…", "doc", () => Export(title, "PDF|*.pdf", path => NoteExport.Print(doc, title, path))));
            list.Add(row("Print…", "printer", () => PrintNote(doc, title)));
            ShowMenu(list, screen);
        }

        void Shared_(Action run)
        {
            try { run(); }
            catch (Exception ex) { Program.Log("Note share: " + ex); Tell("Couldn't share this note"); }
        }

        void Tell(string message) { if (!IsDisposed) MacSheet.Show(this, message, "", "OK"); }

        void Mail(string title, string body)
        {
            string url = "mailto:?subject=" + Uri.EscapeDataString(NoteExport.Cut(title, 150)) + "&body=";
            string escaped = body.Length < 1900 ? Uri.EscapeDataString(body) : null;
            bool tooLong = escaped == null || url.Length + escaped.Length > 1900; // mail links have a length limit
            if (tooLong) Clipboard.SetText(body);
            using (Process.Start(new ProcessStartInfo(tooLong ? url : url + escaped) { UseShellExecute = true })) { }
            if (tooLong) MacSheet.Show(this, "Note copied", "It is too long for a mail link. Paste it into the draft.", "OK");
        }

        void Export(string title, string filter, Action<string> write)
        {
            string name = Regex.Replace(NoteExport.Cut(title, 80), "[\\\\/:*?\"<>|\\x00-\\x1f]", " ").Trim(' ', '.');
            if (Regex.IsMatch(name, @"^(con|prn|aux|nul|com\d|lpt\d)$", RegexOptions.IgnoreCase) || name.Length == 0) name = "Note";
            using (var d = new MacSaveDialog { Filter = filter, FileName = name, InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) })
                if (d.ShowDialog(this) == DialogResult.OK) write(d.FileName);
        }

        void PrintNote(RichText doc, string title)
        {
            using (var print = NoteExport.Document(doc, title))
                if (MacListPanel.Print(this, print)) print.Print();
        }
    }

    static class NoteExport
    {
        public static string Cut(string s, int max) { return s.Length <= max ? s : s.Substring(0, char.IsHighSurrogate(s[max - 1]) ? max - 1 : max); }

        public static string Title(RichText doc) { return doc.Text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "Note"; }

        public static string Plain(RichText doc)
        {
            string[] lines = doc.Text.Split('\n');
            int number = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                int list = i < doc.Paras.Count ? RichText.List(doc.Paras[i]) : 0;
                number = list == RichText.Number ? number + 1 : 0;
                lines[i] = (list == RichText.Bullet ? "• " : list == RichText.Number ? number + ". " : list == RichText.Box ? "☐ " : list == RichText.Ticked ? "☑ " : "") + lines[i];
            }
            return string.Join("\r\n", lines);
        }

        public static string Markdown(RichText doc)
        {
            string[] lines = doc.Text.Split('\n');
            var b = new StringBuilder();
            int at = 0, number = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                int para = i < doc.Paras.Count ? doc.Paras[i] : 0, list = RichText.List(para), head = RichText.Heading(para);
                number = list == RichText.Number ? number + 1 : 0;
                b.Append(list == RichText.Bullet ? "- " : list == RichText.Number ? number + ". " : list == RichText.Box ? "- [ ] " : list == RichText.Ticked ? "- [x] " : head == 1 ? "# " : head == 2 ? "## " : "");
                int end = at + lines[i].Length;
                for (int j = at, k; j < end; j = k)
                {
                    int style = doc.Styles[j] & (RichText.Bold | RichText.Italic | RichText.Strike);
                    for (k = j + 1; k < end && (doc.Styles[k] & (RichText.Bold | RichText.Italic | RichText.Strike)) == style; k++) { }
                    string run = doc.Text.Substring(j, k - j), core = run.Trim();
                    if (style == 0 || core.Length == 0) { b.Append(run); continue; }
                    string mark = ((style & RichText.Strike) != 0 ? "~~" : "") + ((style & RichText.Bold) != 0 ? "**" : "") + ((style & RichText.Italic) != 0 ? "*" : "");
                    int lead = run.Length - run.TrimStart().Length;
                    b.Append(run, 0, lead).Append(mark).Append(core).Append(new string(mark.Reverse().ToArray())).Append(run.Substring(lead + core.Length));
                }
                // two spaces keep a line break between plain lines
                if (i < lines.Length - 1) b.Append(list == 0 && head == 0 && lines[i].Length > 0 ? "  \r\n" : "\r\n");
                at = end + 1;
            }
            return b.ToString();
        }

        // Pages of the note in the editor's own layout, in hundredths of an inch.
        public static PrintDocument Document(RichText doc, string title)
        {
            var print = new PrintDocument { DocumentName = Cut(title, 80), PrintController = new StandardPrintController() };
            RichLayout lay = null;
            int next = 0;
            print.BeginPrint += (s, e) => next = 0;
            print.PrintPage += (s, e) =>
            {
                Graphics g = e.Graphics;
                float hardX = e.PageSettings.HardMarginX, hardY = e.PageSettings.HardMarginY;
                g.PageUnit = GraphicsUnit.Pixel;
                g.ScaleTransform(g.DpiX / 100f, g.DpiY / 100f);
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                var box = new RectangleF(e.MarginBounds.X - hardX, e.MarginBounds.Y - hardY, e.MarginBounds.Width, e.MarginBounds.Height);
                if (lay == null) lay = new RichLayout(doc, 15, box.Width - 4);
                float top = lay.Rows[next].Y, bottom = top;
                while (next < lay.Rows.Count && (lay.Rows[next].Y + lay.Rows[next].H - top <= box.Height || bottom == top)) { bottom = lay.Rows[next].Y + lay.Rows[next].H; next++; }
                lay.Draw(g, new PointF(box.X, box.Y - top), new RectangleF(box.X - 30, box.Y, box.Width + 60, bottom - top), Color.Black, 0, 0, -1);
                e.HasMorePages = next < lay.Rows.Count;
            };
            return print;
        }

        // To a PDF file through Windows' own PDF printer.
        public static void Print(RichText doc, string title, string path)
        {
            using (var print = Document(doc, title))
            {
                print.PrinterSettings.PrinterName = "Microsoft Print to PDF";
                if (!print.PrinterSettings.IsValid) throw new InvalidOperationException("Microsoft Print to PDF is not installed");
                print.PrinterSettings.PrintToFile = true;
                print.PrinterSettings.PrintFileName = path;
                print.Print();
            }
        }
    }
}
