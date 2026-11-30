// The island's short-lived pills (notification, power, copied, toast), all on the panel's tokens: one inset, a round
// icon well, primary text and secondary detail, neutral greys.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace MacDock
{
    sealed partial class IslandForm
    {
        // The icon's round well at the left of a 48-unit pill; returns where the text starts.
        float PopWell(Graphics g, RectangleF pill, int alpha, out PointF centre)
        {
            const float d = IslandTheme.PopWell;
            var well = new RectangleF(pill.Left + (pill.Height - d) / 2, pill.Top + (pill.Height - d) / 2, d, d);
            centre = new PointF(well.Left + d / 2, well.Top + d / 2);
            using (var b = new SolidBrush(A(IslandTheme.Button, alpha))) g.FillEllipse(b, well);
            return well.Right + 10;
        }

        static StringFormat PopFormat(StringAlignment across)
        {
            return new StringFormat { Alignment = across, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        }

        // ---------- shared text layout: every pop-up places its text by baseline ----------

        static StringFormat PopType(StringAlignment across)
        {
            var f = new StringFormat(StringFormat.GenericTypographic) { Alignment = across, LineAlignment = StringAlignment.Near, Trimming = StringTrimming.EllipsisCharacter };
            f.FormatFlags |= StringFormatFlags.NoWrap;
            return f;
        }

        static float PopEm(Graphics g, Font f) { return f.Unit == GraphicsUnit.Pixel || f.Unit == GraphicsUnit.World ? f.Size : f.SizeInPoints * g.DpiY / 72f; }
        static float PopCap(Graphics g, Font f) { return PopEm(g, f) * IslandTheme.CapHeight; }
        static float PopAscent(Graphics g, Font f) { return PopEm(g, f) * f.FontFamily.GetCellAscent(f.Style) / f.FontFamily.GetEmHeight(f.Style); }
        static float PopWidth(Graphics g, string s, Font f) { using (var t = PopType(StringAlignment.Near)) return (float)Math.Ceiling(g.MeasureString(s ?? "", f, PointF.Empty, t).Width) + 1; }

        // The box whose first line sits on "baseline"; long text ends in an ellipsis at its right edge.
        static RectangleF PopBox(Graphics g, Font f, float x, float width, float baseline)
        {
            return new RectangleF(x, baseline - PopAscent(g, f), Math.Max(0, width), PopEm(g, f) * 1.5f);
        }

        void PopLine(Graphics g, string s, Font f, Brush b, float x, float width, float baseline, StringAlignment across = StringAlignment.Near)
        {
            if (width < 1 || string.IsNullOrEmpty(s)) return;
            using (var t = PopType(across)) g.DrawString(s, f, b, PopBox(g, f, x, width, baseline), t);
        }

        // One row: the title on the left and the value on the right share a baseline; capitals are centred on cy.
        void PopRow(Graphics g, string title, Brush tb, string value, Font valueFont, Brush vb, float x, float right, float cy)
        {
            float baseline = (float)Math.Round(cy + PopCap(g, boldFont) / 2), room = right - x, v = 0;
            if (!string.IsNullOrEmpty(value))
            {
                // A long value gives way to the title, but always keeps 45% of the row.
                v = Math.Min(PopWidth(g, value, valueFont), Math.Max(room * 0.45f, room - PopWidth(g, title, boldFont) - IslandTheme.PopGap));
                PopLine(g, value, valueFont, vb, right - v, v, baseline, StringAlignment.Far);
                v += IslandTheme.PopGap;
            }
            PopLine(g, title, boldFont, tb, x, room - v, baseline);
        }

        void DrawCopy(Graphics g, RectangleF pill, Brush white, Brush gray, int alpha)
        {
            PointF c;
            float x = PopWell(g, pill, alpha, out c), right = pill.Right - IslandTheme.PopInset;
            IslandTheme.DocOnDoc(g, c.X, c.Y, A(IslandTheme.Accent, alpha));
            using (var detail = new SolidBrush(A(IslandTheme.TextSecondary, alpha)))
                PopRow(g, "Copied", white, copyText, bodyFont, detail, x, right, pill.Top + pill.Height / 2f);
        }

        void DrawPower(Graphics g, RectangleF pill, int alpha, StringFormat left)
        {
            const float d = IslandTheme.PopWell;
            float ringLeft = pill.Left + (pill.Height - d) / 2, x = ringLeft + d + IslandTheme.PopGap;
            DrawBatteryRing(g, ringLeft, pill.Top + (pill.Height - d) / 2, d, SystemInfo.BatteryPercent, SystemInfo.OnAc || SystemInfo.Charging, SystemInfo.Saver, "macbook", alpha);
            using (var title = new SolidBrush(A(IslandTheme.TextPrimary, alpha)))
            using (var level = new SolidBrush(A(powerColor, alpha)))
            {
                // The percentage has its own column on the right; the title does not repeat it.
                string text = (powerText ?? "").Replace("  " + SystemInfo.BatteryPercent + "%", "");
                PopRow(g, text, title, SystemInfo.BatteryPercent + "%", boldFont, level, x, pill.Right - IslandTheme.PopInset, pill.Top + pill.Height / 2f);
            }
        }

        void DrawToast(Graphics g, RectangleF pill, Brush white, Brush gray, int alpha)
        {
            if (toastKind == ToastDrive) { DrawDrivePop(g, pill, alpha); return; }
            if (toastKind == ToastDisplays) { DrawDisplayPop(g, pill, alpha); return; }
            PointF c;
            float x = PopWell(g, pill, alpha, out c), right = pill.Right - IslandTheme.PopInset, cy = pill.Top + pill.Height / 2f;
            // Action pop-ups show the SF Symbol for the action, never the MacDock icon.
            DrawToastIcon(g, c.X, c.Y, A(toastColor, alpha));
            using (var detail = new SolidBrush(A(IslandTheme.TextSecondary, alpha)))
            {
                if (toastBar < 0) { PopRow(g, toastText, white, toastSub, bodyFont, detail, x, right, cy); return; }
                float label = Math.Max(104, PopWidth(g, toastText, boldFont) + IslandTheme.PopGap);
                PopLine(g, toastText, boldFont, white, x, label, (float)Math.Round(cy + PopCap(g, boldFont) / 2));
                var track = new RectangleF(x + label, cy - 3, right - (x + label), 6);
                using (var empty = new SolidBrush(A(IslandTheme.Button, alpha)))
                using (var path = Layered.RoundedRect(track, 3)) g.FillPath(empty, path);
                double shown = toastMoving ? aLevel.Value : toastBar;
                if (shown <= 0.01) return;
                var level = new RectangleF(track.Left, track.Top, Math.Max(6, (float)(track.Width * Math.Min(1.0, shown))), track.Height);
                using (var fill = new SolidBrush(A(IslandTheme.TextPrimary, alpha)))
                using (var path = Layered.RoundedRect(level, 3)) g.FillPath(fill, path);
            }
        }

        // The large form of a notification: the app's icon the same distance from the top, bottom and left.
        void DrawLargeNotification(Graphics g, RectangleF pill, NotificationInfo n, Brush white, StringFormat left, int alpha)
        {
            const float d = 48;
            float inset = (pill.Height - d) / 2, x = pill.Left + inset, y = pill.Top + inset;
            Bitmap icon = IconFor(n);
            if (icon != null)
                using (var ia = new ImageAttributes())
                {
                    ia.SetColorMatrix(new ColorMatrix { Matrix33 = alpha / 255f });
                    g.DrawImage(icon, new Rectangle((int)x, (int)y, (int)d, (int)d), 0, 0, icon.Width, icon.Height, GraphicsUnit.Pixel, ia);
                }
            else
            {
                using (GraphicsPath p = Continuous(new RectangleF(x, y, d, d), 12f))
                using (var badge = new SolidBrush(A(AppColor(n.App), alpha))) g.FillPath(badge, p);
                using (var mid = PopFormat(StringAlignment.Center))
                    g.DrawString(string.IsNullOrEmpty(n.App) ? "!" : n.App.Substring(0, 1).ToUpperInvariant(), boldFont, white, new RectangleF(x, y, d, d + 1), mid);
            }
            float tx = x + d + IslandTheme.PopGap + 2, tw = pill.Right - IslandTheme.PopInset - tx;
            // Three lines as one block, centred on the icon.
            float a = PopCap(g, nameFont), b = PopCap(g, boldFont), c = PopCap(g, bodyFont), gap = IslandTheme.PopLineGap + 1;
            float first = (float)Math.Round(pill.Top + pill.Height / 2f - (a + b + c + gap * 2) / 2 + a), second = (float)Math.Round(first + gap + b), third = (float)Math.Round(second + gap + c);
            using (var tertiary = new SolidBrush(A(IslandTheme.TextSecondary, alpha)))
            using (var type = PopType(StringAlignment.Near))
            {
                PopLine(g, (n.App ?? "").ToUpperInvariant(), nameFont, tertiary, tx, tw, first);
                DrawRich(g, n.Title, boldFont, white, PopBox(g, boldFont, tx, tw, second), type);
                DrawRich(g, n.Body, bodyFont, tertiary, PopBox(g, bodyFont, tx, tw, third), type);
            }
        }
    }
}
