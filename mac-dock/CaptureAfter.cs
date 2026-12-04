// Where a finished screenshot or recording shows its thumbnail (dock.txt: capture-after = island | floating | both),
// and the island's own live-activity pop-up for it. Unset: island.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace MacDock
{
    static class CaptureAfter
    {
        public static string Choice { get { return SetCfg.Get("capture-after") ?? "island"; } set { SetCfg.Set("capture-after", value, false); } }
        public static bool Island { get { string v = Choice; return v == "island" || v == "both"; } }

        // Set by the island; false when it can't show the pop-up right now.
        internal static Func<Shot, bool> IslandShot;
        internal static Func<string, bool> IslandFile;

        // For callers that bring their own handler (the screenshot widget). Takes over shot.Image.
        public static void Shot(Shot s)
        {
            if (Island && IslandShot != null && IslandShot(s)) return;
            CaptureCard.Show(s);
        }

        // A finished recording.
        public static void File(string path)
        {
            bool shown = Island && IslandFile != null && IslandFile(path);
            if (!shown || Choice == "both") CaptureCard.Show(path, false, true);
        }
    }

    sealed partial class IslandForm
    {
        const int ToastShot = 46, ShotPopW = 420, ShotPopH = 76;
        Bitmap capThumb;
        string capFile, capTitle, capSub, capLength;
        Shot capShot;           // null for a recording

        bool CanPop { get { return !IsDisposed && !InvokeRequired && Enabled && Visible; } }

        // False: the caller shows the floating thumbnail instead (and still owns s.Image).
        bool PopShot(Shot s)
        {
            if (!ShotsOn || !CanPop) return false;
            Bitmap card = CaptureAfter.Choice == "both" ? ScreenCapture.Copy(s.Image, new Rectangle(Point.Empty, s.Image.Size)) : null;
            KeepShot(s); // the screenshot card in the stack shows it too
            SetThumb(CapThumb(s.Image));
            capShot = s; capFile = s.Path; capLength = null;
            capTitle = "Screenshot"; capSub = s.Path != null ? "Saved and copied" : "Copied to clipboard";
            OpenShotPop();
            if (card != null) CaptureCard.Show(s, card);
            return true;
        }

        bool PopRecording(string path)
        {
            if (!CanPop) return false;
            SetThumb(null);
            capShot = null; capFile = path; capLength = null;
            capTitle = "Screen recording"; capSub = "Saved";
            OpenShotPop();
            var t = new Thread(() =>
            {
                Bitmap b = null;
                string time = null;
                try
                {
                    ScreenCapture.WaitSaved(path);
                    time = CaptureCard.Duration(path);
                    using (Bitmap raw = ShellIcons.LoadThumb(path, 512)) if (raw != null) b = CapThumb(raw);
                }
                catch (Exception e) { Program.Log("Island recording thumbnail: " + e.Message); }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (capFile != path) { if (b != null) b.Dispose(); return; }
                        SetThumb(b); capLength = time;
                        if (mode == Mode.Toast && toastKind == ToastShot) Redraw();
                    }));
                }
                catch { if (b != null) b.Dispose(); }
            });
            t.SetApartmentState(ApartmentState.STA); // shell thumbnails
            t.IsBackground = true;
            t.Start();
            return true;
        }

        void SetThumb(Bitmap b) { if (capThumb != null) capThumb.Dispose(); capThumb = b; }

        // Twice the size it is drawn at 100 %, cropped to fill, so it stays sharp when scaled.
        static Bitmap CapThumb(Image src)
        {
            var b = new Bitmap(192, 120, PixelFormat.Format32bppPArgb);
            float k = Math.Max(b.Width / (float)src.Width, b.Height / (float)src.Height);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(src, new RectangleF((b.Width - src.Width * k) / 2, (b.Height - src.Height * k) / 2, src.Width * k, src.Height * k));
            }
            return b;
        }

        void OpenShotPop()
        {
            toastKind = ToastShot; toastText = capTitle; toastSub = capSub; toastGlyph = "shot"; toastBar = -1; toastColor = Color.White;
            toastMoving = false;
            toastClick = () => ShotPopRun(CaptureAction.Open);
            ClosePanel();
            mode = Mode.Toast;
            until = DateTime.Now.AddSeconds(6);
            Wake();
            Redraw();
        }

        void ShotPopRun(CaptureAction a)
        {
            try
            {
                string f = capShot != null ? ShotFile() : capFile;
                until = DateTime.Now.AddSeconds(4);
                bool done = CaptureActions.Run(a, f);
                // Copy keeps its file on the clipboard and is finished too; an unconfirmed Delete stays.
                if (done || a == CaptureAction.Copy) mode = Mode.Idle;
                if (done && a == CaptureAction.Delete && capShot == lastShot) { shotSaved = false; shotAt = DateTime.MinValue; }
                Wake();
                Redraw();
            }
            catch (Exception e) { Program.Log("Island capture pop-up: " + e.Message); ScreenCapture.Toast("Couldn't use that capture"); }
        }

        void DrawShotPop(Graphics g, RectangleF pill, int alpha)
        {
            var t = new RectangleF(pill.Left + 12, pill.Top + (pill.Height - 56) / 2f, 90, 56);
            using (var path = Layered.RoundedRect(t, 10))
            {
                using (var b = new SolidBrush(A(IslandTheme.Button, alpha))) g.FillPath(b, path);
                if (capThumb != null)
                    using (var tb = new TextureBrush(capThumb, WrapMode.Clamp))
                    {
                        tb.TranslateTransform(t.X, t.Y);
                        tb.ScaleTransform(t.Width / capThumb.Width, t.Height / capThumb.Height);
                        g.FillPath(tb, path);
                    }
                else IslandSharp.Cc(g, capShot == null ? "rec" : "shot", t.Left + t.Width / 2, t.Top + t.Height / 2, 0.9f, A(Color.White, alpha));
                using (var pen = new Pen(A(Color.FromArgb(60, 255, 255, 255), alpha), 1f)) g.DrawPath(pen, path);
            }

            float x = t.Right + 12, right = pill.Right - 14;
            var close = new Rectangle((int)right - 22, (int)pill.Top + 9, 22, 22);
            hits.Add(new Hit { Rect = close, Click = () => { mode = Mode.Idle; Wake(); } });
            IslandGlyphs.DrawSharp(g, "xmark", close.Left + 11, close.Top + 11, 0.45f, A(IslandTheme.TextSecondary, alpha));

            string sub = capLength != null ? capSub + " · " + capLength : capSub;
            using (var title = new SolidBrush(A(IslandTheme.TextPrimary, alpha)))
            using (var detail = new SolidBrush(A(IslandTheme.TextSecondary, alpha)))
            {
                float baseline = (float)Math.Round(pill.Top + 15 + PopCap(g, boldFont));
                float w = PopWidth(g, capTitle, boldFont);
                PopLine(g, capTitle, boldFont, title, x, w, baseline);
                PopLine(g, sub, nameFont, detail, x + w + 8, Math.Max(0, close.Left - 4 - (x + w + 8)), baseline);
            }

            // A clipboard-only shot has no file to show or delete.
            CaptureAction[] row = capShot != null && capShot.Path == null ? CaptureActions.Unsaved : CaptureActions.Saved;
            Point cur = PointToClient(Cursor.Position);
            float cell = (right - x + 6) / CaptureActions.Saved.Length;
            for (int i = 0; i < row.Length; i++)
            {
                CaptureAction a = row[i];
                var hit = new Rectangle((int)(x + i * cell), (int)(pill.Bottom - 38), (int)cell - 6, 28);
                hits.Add(new Hit { Rect = hit, Click = () => ShotPopRun(a) });
                using (var path = Layered.RoundedRect(hit, 14))
                using (var b = new SolidBrush(A(CaptureActions.Plate(a, capFile, !PressFx.On && hit.Contains(cur)), alpha))) g.FillPath(b, path);
                CaptureActions.Glyph(g, a, hit.Left + hit.Width / 2f, hit.Top + hit.Height / 2f, 0.82f, A(CaptureActions.Ink(a, capFile), alpha));
            }
        }
    }
}
