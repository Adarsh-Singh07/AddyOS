# Processes addy-icon-raw.png and addy-logo-raw.png:
# Removes outer backgrounds + Gemini sparkle watermark, applies an anti-aliased macOS squircle mask,
# and outputs:
#   - addy-icon.png (256x256 transparent PNG)
#   - addy-logo.png / addy-logo-dark.png (transparent horizontal header logo)
#   - ..\addyos.ico (multi-res 16/32/48/64/128/256px PNG-encoded Windows ICO)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$assets = $PSScriptRoot
$rawIconPath = Join-Path $assets "addy-icon-raw.png"
$rawLogoPath = Join-Path $assets "addy-logo-raw.png"
$outIconPng = Join-Path $assets "addy-icon.png"
$outLogoLight = Join-Path $assets "addy-logo.png"
$outLogoDark = Join-Path $assets "addy-logo-dark.png"
$outIco = Join-Path (Split-Path $assets -Parent) "addyos.ico"

Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

public static class BrandingProcessor {
    static float Clamp01(float v) { return v < 0f ? 0f : (v > 1f ? 1f : v); }

    // Continuous macOS superellipse / rounded-squircle signed distance fade (~1.5px anti-aliased edge)
    static float SquircleAlpha(float x, float y, float size, float pad, float cornerRatio, float p) {
        float half = size * 0.5f - pad;
        float cx = x - size * 0.5f;
        float cy = y - size * 0.5f;
        float ax = Math.Abs(cx) / half;
        float ay = Math.Abs(cy) / half;
        // Blend rounded rect + slight superellipse curvature for true Apple silhouette
        double d = Math.Pow(Math.Pow(ax, p) + Math.Pow(ay, p), 1.0 / p);
        float pxDist = (float)((1.0 - d) * half);
        return Clamp01(pxDist * 0.85f + 0.5f);
    }

    public static void BuildIcon(string srcPath, string outPng, string outIco) {
        using (var src = new Bitmap(srcPath)) {
            // Exact rim box measured from image corners (190..833 in 1024x1024) + tiny margin
            int left = 191, top = 190, size = 642;
            if (src.Width != 1024 || src.Height != 1024) {
                left = (int)(src.Width * 0.1865f);
                top = (int)(src.Height * 0.1855f);
                size = (int)(src.Width * 0.627f);
            }
            const int OutSize = 256;
            using (var scaled = new Bitmap(OutSize, OutSize, PixelFormat.Format32bppArgb)) {
                using (var g = Graphics.FromImage(scaled)) {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.SmoothingMode = SmoothingMode.HighQuality;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(src, new Rectangle(0, 0, OutSize, OutSize), new Rectangle(left, top, size, size), GraphicsUnit.Pixel);
                }
                for (int y = 0; y < OutSize; y++) {
                    for (int x = 0; x < OutSize; x++) {
                        float a = SquircleAlpha(x + 0.5f, y + 0.5f, OutSize, 1.5f, 0.225f, 5.4f);
                        Color c = scaled.GetPixel(x, y);
                        int alpha = (int)Math.Round(a * 255f);
                        if (alpha <= 1) scaled.SetPixel(x, y, Color.FromArgb(0, 0, 0, 0));
                        else if (alpha < 255) scaled.SetPixel(x, y, Color.FromArgb(alpha, c.R, c.G, c.B));
                    }
                }
                scaled.Save(outPng, ImageFormat.Png);
                SaveMultiResIco(scaled, outIco);
            }
        }
    }

    static void SaveMultiResIco(Bitmap master256, string outIco) {
        int[] sizes = new int[] { 16, 32, 48, 64, 128, 256 };
        var pngs = new List<byte[]>();
        foreach (int sz in sizes) {
            using (var b = new Bitmap(sz, sz, PixelFormat.Format32bppArgb)) {
                using (var g = Graphics.FromImage(b)) {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.SmoothingMode = SmoothingMode.HighQuality;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(master256, 0, 0, sz, sz);
                }
                using (var ms = new MemoryStream()) {
                    b.Save(ms, ImageFormat.Png);
                    pngs.Add(ms.ToArray());
                }
            }
        }
        using (var fs = new FileStream(outIco, FileMode.Create, FileAccess.Write))
        using (var bw = new BinaryWriter(fs)) {
            bw.Write((ushort)0); // reserved
            bw.Write((ushort)1); // type = ICO
            bw.Write((ushort)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++) {
                int s = sizes[i];
                bw.Write((byte)(s >= 256 ? 0 : s));
                bw.Write((byte)(s >= 256 ? 0 : s));
                bw.Write((byte)0);
                bw.Write((byte)0);
                bw.Write((ushort)1);
                bw.Write((ushort)32);
                bw.Write((uint)pngs[i].Length);
                bw.Write((uint)offset);
                offset += pngs[i].Length;
            }
            foreach (byte[] data in pngs) bw.Write(data);
        }
    }

    public static void BuildLogo(string iconPngPath, string outLight, string outDark) {
        RenderWordmark(iconPngPath, outLight, Color.FromArgb(28, 32, 42), Color.FromArgb(62, 68, 82));
        RenderWordmark(iconPngPath, outDark, Color.FromArgb(245, 247, 252), Color.FromArgb(190, 200, 220));
    }

    static void RenderWordmark(string iconPngPath, string outPath, Color addyColor, Color osColor) {
        const int W = 720, H = 192;
        using (var icon = new Bitmap(iconPngPath))
        using (var bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb))
        using (var g = Graphics.FromImage(bmp)) {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

            int iconSize = 152;
            int iconY = (H - iconSize) / 2;
            g.DrawImage(icon, new Rectangle(18, iconY, iconSize, iconSize));

            using (var fam = new FontFamily("Segoe UI"))
            using (var fAddy = new Font(fam, 74f, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var fOs = new Font(fam, 74f, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var bAddy = new SolidBrush(addyColor))
            using (var bOs = new SolidBrush(osColor))
            using (var sf = new StringFormat(StringFormat.GenericTypographic) { LineAlignment = StringAlignment.Center }) {
                float textX = 18 + iconSize + 24;
                float cy = H / 2f - 4f;
                SizeF szA = g.MeasureString("Addy", fAddy, 1000, sf);
                g.DrawString("Addy", fAddy, bAddy, new PointF(textX, cy), sf);
                g.DrawString("OS", fOs, bOs, new PointF(textX + szA.Width + 2f, cy), sf);
            }
            bmp.Save(outPath, ImageFormat.Png);
        }
    }
}
"@

[BrandingProcessor]::BuildIcon($rawIconPath, $outIconPng, $outIco)
[BrandingProcessor]::BuildLogo($outIconPng, $outLogoLight, $outLogoDark)
Get-ChildItem $outIconPng, $outLogoLight, $outLogoDark, $outIco | Select-Object Name, Length
& "$PSScriptRoot\..\check-icon.ps1" $outIco -ea 0
