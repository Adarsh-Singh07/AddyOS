// Dock widgets "Reduce File Size" and "Convert File" (images and PDFs): click for options and a file picker, or drop files on the tile.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace MacDock
{
    // File picker and one-line prompts shared by the widgets, island cards and Settings.
    static class ImageToolUi
    {
        // On its own thread, so the dock and island keep animating while the dialog is open.
        public static void Pick(bool convert)
        {
            Widgets.ClosePopover();
            var t = new Thread(delegate ()
            {
                try
                {
                    using (var owner = new Form { FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, TopMost = true, Opacity = 0, StartPosition = FormStartPosition.CenterScreen, Size = new Size(1, 1) })
                    using (var od = new OpenFileDialog { Title = convert ? "Convert images or PDFs" : "Reduce file size", Filter = ImageTools.FileFilter, Multiselect = true })
                    {
                        owner.Show(); owner.Activate();
                        if (od.ShowDialog(owner) != DialogResult.OK) return;
                        if (convert) ImageJobs.Convert(od.FileNames); else ImageJobs.Reduce(od.FileNames);
                    }
                }
                catch (Exception e) { Program.Log(e); }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
        }

        // Runs after the click that asked for it has returned (a popover or card may be closing).
        static void Later(Action a)
        {
            Widgets.ClosePopover();
            var t = new System.Windows.Forms.Timer { Interval = 200 };
            t.Tick += (s, e) => { t.Stop(); t.Dispose(); try { a(); } catch (Exception ex) { Program.Log(ex); } };
            t.Start();
        }

        public static void AskKb(Action done)
        {
            Later(() =>
            {
                string s = Microsoft.VisualBasic.Interaction.InputBox("Largest file size in KB:", "Reduce file size", ImageTools.TargetKb.ToString());
                int v;
                if (int.TryParse(s.Trim(), out v) && v > 0 && v <= 100000) ImageTools.TargetKb = v;
                if (done != null) done();
            });
        }

        public static void AskSize(Action done)
        {
            Later(() =>
            {
                string cur = ImageTools.PixelSize == "keep" ? "600x600" : ImageTools.PixelSize;
                string s = Microsoft.VisualBasic.Interaction.InputBox("Width x height in pixels:", "Exact image size", cur).Trim();
                Size z;
                if (ImageTools.TryParseSize(s, out z)) ImageTools.PixelSize = z.Width + "x" + z.Height;
                if (done != null) done();
            });
        }

        public static string FolderName(string dir)
        {
            string name = System.IO.Path.GetFileName(dir.TrimEnd(System.IO.Path.DirectorySeparatorChar));
            return Typography.Safe(name.Length == 0 ? dir : name);
        }

        public static void AskFolder(Action done)
        {
            Later(() =>
            {
                using (var owner = new Form { FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, TopMost = true, Opacity = 0, StartPosition = FormStartPosition.CenterScreen, Size = new Size(1, 1) })
                using (var fd = new FolderBrowserDialog { Description = "Folder for reduced and converted files", SelectedPath = ImageTools.OutDir ?? "" })
                {
                    owner.Show(); owner.Activate();
                    if (fd.ShowDialog(owner) == DialogResult.OK) ImageTools.OutDir = fd.SelectedPath;
                }
                if (done != null) done();
            });
        }

        public static void Next(int[] options, Action<int> set, int current)
        {
            int i = Array.IndexOf(options, current);
            set(options[(i + 1) % options.Length]);
        }
        public static void Next(string[] options, Action<string> set, string current)
        {
            int i = Array.IndexOf(options, current);
            set(options[(i + 1) % options.Length]);
        }

        // Two small glyphs on a 20-unit grid: arrows pressing a picture smaller, and two arrows going round.
        public static void Glyph(Graphics g, bool convert, float cx, float cy, float scale, Color color)
        {
            var st = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(cx, cy);
            g.ScaleTransform(scale, scale);
            using (var p = new Pen(color, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                if (convert)
                {
                    g.DrawArc(p, -7, -7, 14, 14, 200, 140); g.DrawLines(p, new[] { new PointF(6.8f, -7f), new PointF(6.6f, -3f), new PointF(2.8f, -3.6f) });
                    g.DrawArc(p, -7, -7, 14, 14, 20, 140); g.DrawLines(p, new[] { new PointF(-6.8f, 7f), new PointF(-6.6f, 3f), new PointF(-2.8f, 3.6f) });
                }
                else
                {
                    g.DrawRectangle(p, -3.5f, -3.5f, 7, 7);
                    for (int sx = -1; sx <= 1; sx += 2)
                        for (int sy = -1; sy <= 1; sy += 2)
                        {
                            g.DrawLine(p, sx * 9, sy * 9, sx * 6, sy * 6);
                            g.DrawLines(p, new[] { new PointF(sx * 6f, sy * 8.6f), new PointF(sx * 6f, sy * 6f), new PointF(sx * 8.6f, sy * 6f) });
                        }
                }
            }
            g.Restore(st);
        }
    }

    abstract class ImageWidget : DockWidget
    {
        public abstract bool ConvertTool { get; }
        public override string Category { get { return "Utilities"; } }

        // ---------- drops on the dock tile (called by the dock's drag code) ----------
        static ImageWidget At(string target) { return target != null && target.StartsWith("widget|") ? Widgets.Find(target.Substring(7)) as ImageWidget : null; }
        static bool Takes(ImageWidget w, string[] files) { return w != null && ImageTools.AllAccepted(files); }
        public static bool Accepts(string target, string[] files) { return Takes(At(target), files); }
        public static bool Drop(string target, string[] files)
        {
            ImageWidget w = At(target);
            if (!Takes(w, files)) return false;
            var copy = (string[])files.Clone();
            if (w.ConvertTool) ImageJobs.Convert(copy); else ImageJobs.Reduce(copy);
            return true;
        }

        protected static WidgetRow Choice(IEnumerable<string> labels, IEnumerable<bool> on, IEnumerable<Action> clicks)
        {
            Action[] a = clicks.ToArray();
            var r = WidgetRow.Buttons(labels.Select((t, i) => WidgetRow.B(t, a[i])).ToArray());
            r.BtnOn = on.ToList();
            return r;
        }

        protected void Footer(List<WidgetRow> l, string last)
        {
            string dir = ImageTools.OutDir;
            l.Add(Choice(new[] { "Save next to original", dir == null ? "Save to folder…" : "In " + ImageToolUi.FolderName(dir) }, new[] { dir == null, dir != null },
                new Action[] { () => ImageTools.OutDir = null, () => ImageToolUi.AskFolder(null) }));
            l.Add(WidgetRow.Buttons(WidgetRow.B("Pick files…", () => ImageToolUi.Pick(ConvertTool))));
            l.Add(WidgetRow.Line(ImageJobs.Busy ? "Working…" : last ?? "Or drop files on the tile", ""));
            string notice = ConvertTool || ImageJobs.Busy ? null : ImageJobs.LastNotice;
            if (notice != null)
                foreach (string part in notice.Split(new[] { ", " }, StringSplitOptions.None)) l.Add(WidgetRow.Line("⚠ " + char.ToUpper(part[0]) + part.Substring(1), ""));
        }
    }

    sealed class ImageReduceWidget : ImageWidget
    {
        public override bool ConvertTool { get { return false; } }
        public override string Id { get { return "imgreduce"; } }
        public override string Name { get { return "Reduce File Size"; } }
        public override string Desc { get { return "Make a JPEG or PDF under a size limit (images also to an exact pixel size) for upload forms. Drop files on the tile."; } }
        public override string Sig() { return ImageTools.TargetKb + (ImageJobs.Busy ? "b" : ""); }

        public override void DrawTile(Graphics g, int s)
        {
            Plate(g, s, Color.FromArgb(52, 199, 89), Color.FromArgb(24, 140, 70));
            ImageToolUi.Glyph(g, false, s / 2f, s * 0.40f, s / 34f, Color.White);
            Txt(g, ImageJobs.Busy ? "…" : ImageTools.TargetKb + " KB", s * 0.16f, FontStyle.Bold, Color.White, new RectangleF(0, s * 0.72f, s, s * 0.2f), StringAlignment.Center, StringAlignment.Center, null);
        }

        public override List<WidgetRow> Rows()
        {
            int kb = ImageTools.TargetKb; string size = ImageTools.PixelSize; bool crop = ImageTools.Crop;
            var l = new List<WidgetRow>();
            l.Add(WidgetRow.Title("Reduce File Size"));
            l.Add(Choice(ImageTools.KbPresets.Select(k => k.ToString()), ImageTools.KbPresets.Select(k => k == kb),
                ImageTools.KbPresets.Select(k => { int v = k; return (Action)(() => ImageTools.TargetKb = v); })));
            bool customKb = Array.IndexOf(ImageTools.KbPresets, kb) < 0;
            l.Add(Choice(new[] { customKb ? "Limit: " + kb + " KB" : "Other size in KB…" }, new[] { customKb }, new Action[] { () => ImageToolUi.AskKb(null) }));
            foreach (string[] row in new[] { new[] { "keep", "200x230", "413x531" }, new[] { "140x60", "300x300", "custom" } })
            {
                bool custom = Array.IndexOf(ImageTools.SizePresets, size) < 0;
                l.Add(Choice(row.Select(p => p != "custom" ? ImageTools.SizeLabel(p).Replace("Photo ", "") : custom ? ImageTools.SizeLabel(size) : "Custom…"),
                    row.Select(p => p == "custom" ? custom : p == size),
                    row.Select(p => { string v = p; return v == "custom" ? (Action)(() => ImageToolUi.AskSize(null)) : () => ImageTools.PixelSize = v; })));
            }
            if (size != "keep")
                l.Add(Choice(new[] { "Fit (white edges)", "Crop to fill" }, new[] { !crop, crop }, new Action[] { () => ImageTools.Crop = false, () => ImageTools.Crop = true }));
            Footer(l, ImageJobs.LastReduce);
            return l;
        }
    }

    sealed class ImageConvertWidget : ImageWidget
    {
        public override bool ConvertTool { get { return true; } }
        public override string Id { get { return "imgconvert"; } }
        public override string Name { get { return "Convert File"; } }
        public override string Desc { get { return "JPG, PNG, BMP, TIFF, GIF and PDF, both ways; several files become one PDF. Drop files on the tile."; } }
        public override string Sig() { return ImageTools.Format + (ImageJobs.Busy ? "b" : ""); }

        public override void DrawTile(Graphics g, int s)
        {
            Plate(g, s, Color.FromArgb(191, 90, 242), Color.FromArgb(120, 50, 180));
            ImageToolUi.Glyph(g, true, s / 2f, s * 0.40f, s / 34f, Color.White);
            Txt(g, ImageJobs.Busy ? "…" : ImageTools.Format.ToUpperInvariant(), s * 0.16f, FontStyle.Bold, Color.White, new RectangleF(0, s * 0.72f, s, s * 0.2f), StringAlignment.Center, StringAlignment.Center, null);
        }

        public override List<WidgetRow> Rows()
        {
            string format = ImageTools.Format; bool a4 = ImageTools.A4;
            var l = new List<WidgetRow>();
            l.Add(WidgetRow.Title("Convert to"));
            foreach (string[] row in new[] { new[] { "jpg", "png", "pdf" }, new[] { "bmp", "tiff", "gif" } })
                l.Add(Choice(row.Select(f => f.ToUpperInvariant()), row.Select(f => f == format),
                    row.Select(f => { string v = f; return (Action)(() => ImageTools.Format = v); })));
            if (format == "pdf")
                l.Add(Choice(new[] { "A4 pages", "Picture-sized pages" }, new[] { a4, !a4 }, new Action[] { () => ImageTools.A4 = true, () => ImageTools.A4 = false }));
            Footer(l, ImageJobs.LastConvert);
            return l;
        }
    }
}
