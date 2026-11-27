using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace WechatAi
{
    internal static class ComposerOcr
    {
        private const string ChineseText = "[\\u3400-\\u9FFF。，！？、；：…]";

        public static async Task<string> ReadAsync(Bitmap bitmap, CancellationToken token)
        {
            ComposerReading reading = await InspectAsync(bitmap, token).ConfigureAwait(false);
            return reading == null ? null : reading.Text;
        }

        public static async Task<ComposerReading> InspectAsync(Bitmap bitmap, CancellationToken token)
        {
            if (bitmap == null)
                throw new ArgumentNullException("bitmap");

            token.ThrowIfCancellationRequested();
            int width = bitmap.Width;
            int height = bitmap.Height;
            if (width > OcrEngine.MaxImageDimension || height > OcrEngine.MaxImageDimension)
                return null;

            // Doubling small desktop glyphs improves recognition of short draft prefixes.
            int scale = Math.Max(width, height) <= OcrEngine.MaxImageDimension / 2 ? 2 : 1;
            using (SoftwareBitmap image = CreateSoftwareBitmap(bitmap, width * scale, height * scale))
            {
                ComposerReading chinese = await RecognizeAsync(image, "zh-Hans-CN", token).ConfigureAwait(false);
                if (chinese != null && Regex.IsMatch(chinese.Text, "[\\u3400-\\u9FFF]"))
                {
                    string normalized = Regex.Replace(chinese.Text, "(?<=" + ChineseText + ")[ \\t]+(?=" + ChineseText + ")", "");
                    return new ComposerReading(normalized, Unscale(chinese.Bounds, scale));
                }

                ComposerReading result = await RecognizeAsync(image, "en-US", token).ConfigureAwait(false) ?? chinese;
                return result == null ? null : new ComposerReading(result.Text, Unscale(result.Bounds, scale));
            }
        }

        private static SoftwareBitmap CreateSoftwareBitmap(Bitmap source, int width, int height)
        {
            var bounds = new Rectangle(0, 0, width, height);
            using (var converted = new Bitmap(width, height, PixelFormat.Format32bppArgb))
            {
                using (Graphics graphics = Graphics.FromImage(converted))
                {
                    graphics.CompositingMode = CompositingMode.SourceCopy;
                    graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    graphics.DrawImage(source, bounds, 0, 0, source.Width, source.Height, GraphicsUnit.Pixel);
                }

                int rowBytes = checked(width * 4);
                var pixels = new byte[checked(rowBytes * height)];
                BitmapData data = converted.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    for (int row = 0; row < height; row++)
                    {
                        IntPtr scanLine = IntPtr.Add(data.Scan0, row * data.Stride);
                        Marshal.Copy(scanLine, pixels, row * rowBytes, rowBytes);
                    }
                }
                finally
                {
                    converted.UnlockBits(data);
                }

                using (var writer = new DataWriter())
                {
                    writer.WriteBytes(pixels);
                    return SoftwareBitmap.CreateCopyFromBuffer(writer.DetachBuffer(), BitmapPixelFormat.Bgra8,
                        width, height, BitmapAlphaMode.Ignore);
                }
            }
        }

        private static Rectangle Unscale(Rectangle bounds, int scale)
        {
            return Rectangle.FromLTRB(bounds.Left / scale, bounds.Top / scale,
                (int)Math.Ceiling((double)bounds.Right / scale), (int)Math.Ceiling((double)bounds.Bottom / scale));
        }

        private static async Task<ComposerReading> RecognizeAsync(SoftwareBitmap bitmap, string languageTag, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            OcrEngine engine = OcrEngine.TryCreateFromLanguage(new Language(languageTag));
            if (engine == null)
                return null;

            IAsyncOperation<OcrResult> operation = engine.RecognizeAsync(bitmap);
            var completion = new TaskCompletionSource<OcrResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            operation.Completed = (completed, status) =>
            {
                if (status == AsyncStatus.Canceled)
                {
                    completion.TrySetCanceled();
                    return;
                }

                try { completion.TrySetResult(completed.GetResults()); }
                catch (Exception error) { completion.TrySetException(error); }
            };
            OcrResult result = await completion.Task.ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var text = new StringBuilder();
            var bounds = Rectangle.Empty;
            foreach (OcrLine line in result.Lines)
            {
                if (text.Length != 0)
                    text.Append('\n');
                text.Append(line.Text);
                bounds = Rectangle.Empty;
                foreach (OcrWord word in line.Words)
                {
                    Rect box = word.BoundingRect;
                    var wordBounds = Rectangle.FromLTRB((int)Math.Floor(box.Left), (int)Math.Floor(box.Top),
                        (int)Math.Ceiling(box.Right), (int)Math.Ceiling(box.Bottom));
                    bounds = bounds.IsEmpty ? wordBounds : Rectangle.Union(bounds, wordBounds);
                }
            }
            return text.Length == 0 ? null : new ComposerReading(text.ToString(), bounds);
        }
    }

    internal sealed class ComposerReading
    {
        public readonly string Text;
        public readonly Rectangle Bounds;

        public ComposerReading(string text, Rectangle bounds)
        {
            Text = text;
            Bounds = bounds;
        }
    }
}
