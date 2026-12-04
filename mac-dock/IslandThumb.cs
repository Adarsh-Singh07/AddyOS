// Small copies of large pictures, decoded and scaled by WIC. A GDI+ DrawImage doing the same on a worker holds GDI+'s
// own lock for hundreds of milliseconds, and the island's next drawing call waits on it (a frozen card swipe).

using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MacDock
{
    static class Thumbs
    {
        // At most maxW by maxH, never enlarged, premultiplied alpha.
        public static Bitmap Load(string path, int maxW, int maxH)
        {
            int w, h;
            using (var s = File.OpenRead(path))
            {
                BitmapFrame f = BitmapDecoder.Create(s, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
                w = f.PixelWidth; h = f.PixelHeight;
            }
            double k = Math.Min(1.0, Math.Min((double)maxW / w, (double)maxH / h));
            var source = new BitmapImage();
            using (var s = File.OpenRead(path))
            {
                source.BeginInit();
                source.CacheOption = BitmapCacheOption.OnLoad;
                source.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                source.DecodePixelWidth = Math.Max(1, (int)(w * k));
                source.DecodePixelHeight = Math.Max(1, (int)(h * k));
                source.StreamSource = s;
                source.EndInit();
            }
            var pixels = new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
            var small = new Bitmap(pixels.PixelWidth, pixels.PixelHeight, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            BitmapData d = small.LockBits(new Rectangle(0, 0, small.Width, small.Height), ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            try { pixels.CopyPixels(System.Windows.Int32Rect.Empty, d.Scan0, d.Stride * d.Height, d.Stride); }
            finally { small.UnlockBits(d); }
            return small;
        }
    }
}
