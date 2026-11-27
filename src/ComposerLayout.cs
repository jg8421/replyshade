using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WechatAi
{
    internal static class ComposerLayout
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct FrameRect
        {
            internal int Left, Top, Right, Bottom;
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out FrameRect frame, int size);

        internal static Rectangle VisibleFrame(IntPtr window)
        {
            Rectangle bounds = Native.Bounds(window);
            if (bounds.Width <= 0 || bounds.Height <= 0) return Rectangle.Empty;

            // GetWindowRect includes invisible resize borders, even when maximized.
            FrameRect frame;
            if (DwmGetWindowAttribute(window, 9, out frame, Marshal.SizeOf(typeof(FrameRect))) == 0 &&
                frame.Right > frame.Left && frame.Bottom > frame.Top)
            {
                bounds = Rectangle.Intersect(bounds, Rectangle.FromLTRB(frame.Left, frame.Top, frame.Right, frame.Bottom));
            }
            return Rectangle.Intersect(bounds, Screen.FromHandle(window).Bounds);
        }

        internal static Rectangle Find(IntPtr window)
        {
            Rectangle bounds = VisibleFrame(window);
            uint rawDpi = Native.GetDpiForWindow(window);
            int dpi = rawDpi == 0 ? 96 : (int)rawDpi;
            int left = bounds.Left + Scale(dpi, 3);
            int top = Math.Max(bounds.Top + bounds.Height / 2, bounds.Bottom - Scale(dpi, 355));
            var band = Rectangle.FromLTRB(left, top, bounds.Right - Scale(dpi, 3), bounds.Bottom - Scale(dpi, 2));
            if (band.Width < Scale(dpi, 345) || band.Height < Scale(dpi, 110)) return Rectangle.Empty;

            using (var image = new Bitmap(band.Width, band.Height, PixelFormat.Format32bppArgb))
            {
                try
                {
                    using (var graphics = Graphics.FromImage(image))
                        graphics.CopyFromScreen(band.Location, Point.Empty, band.Size, CopyPixelOperation.SourceCopy);
                }
                catch (System.ComponentModel.Win32Exception) { return Rectangle.Empty; }
                Rectangle result = FindInBand(image, dpi);
                if (result.IsEmpty) return result;
                result.Offset(band.Location);
                return result;
            }
        }

        internal static Rectangle FindInBand(Bitmap image, int dpi)
        {
            int width = image.Width;
            int height = image.Height;
            int step = Scale(dpi, 5);
            int pivot = width - Scale(dpi, 156);
            int other = pivot - Scale(dpi, 130);
            if (other < 10) return Rectangle.Empty;

            var rectangle = new Rectangle(0, 0, width, height);
            var pixels = new byte[width * height * 4];
            BitmapData buffer = image.LockBits(rectangle, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int row = 0; row < height; row++)
                    Marshal.Copy(IntPtr.Add(buffer.Scan0, row * buffer.Stride), pixels, row * width * 4, width * 4);
            }
            finally { image.UnlockBits(buffer); }

            int bottomStart = height - Scale(dpi, 47);
            int bottomEnd = height - 2;
            for (int bottom = bottomEnd; bottom >= bottomStart; bottom--)
            {
                if (!HorizontalEdge(pixels, width, pivot, other, bottom, Math.Min(step, height - 1 - bottom))) continue;
                int bottomColor = Gray(pixels, width, pivot, bottom);
                int lowerLeft = FindEdge(pixels, width, pivot, bottom, -1, bottomColor);
                int lowerRight = FindEdge(pixels, width, pivot, bottom, 1, bottomColor);
                if (lowerRight - lowerLeft < Scale(dpi, 315) || width - lowerRight > Scale(dpi, 44)) continue;

                int first = Math.Max(step + 1, bottom - Scale(dpi, 248));
                int last = bottom - Scale(dpi, 65);
                for (int top = last; top >= first; top--)
                {
                    if (!HorizontalEdge(pixels, width, pivot, other, top, step)) continue;
                    int color = Gray(pixels, width, pivot, top);
                    int upperLeft = FindEdge(pixels, width, pivot, top, -1, color);
                    int upperRight = FindEdge(pixels, width, pivot, top, 1, color);
                    if (Math.Abs(upperLeft - lowerLeft) > Scale(dpi, 17) ||
                        Math.Abs(upperRight - lowerRight) > Scale(dpi, 17)) continue;
                    int inside = Gray(pixels, width, pivot, top + step);
                    if (Math.Abs(inside - Gray(pixels, width, other, top + step)) > 5 ||
                        Math.Abs(inside - Gray(pixels, width, pivot, bottom - step)) > 10) continue;
                    return Rectangle.FromLTRB(upperLeft, top, upperRight, bottom);
                }
            }
            return Rectangle.Empty;
        }

        private static bool HorizontalEdge(byte[] pixels, int width, int x, int other, int y, int step)
        {
            int value = Gray(pixels, width, x, y);
            if (Math.Abs(value - Gray(pixels, width, other, y)) > 4) return false;
            int above = Gray(pixels, width, x, y - step);
            int below = Gray(pixels, width, x, y + step);
            return (value <= Math.Min(above, below) - 5 || value >= Math.Max(above, below) + 5) &&
                Math.Max(Math.Abs(value - above), Math.Abs(value - below)) >= 9;
        }

        private static int FindEdge(byte[] pixels, int width, int start, int y, int direction, int color)
        {
            int x = start;
            for (int next = x + direction; next > 0 && next < width - 1; next += direction)
            {
                if (Math.Abs(Gray(pixels, width, next, y) - color) > 5) break;
                x = next;
            }
            return x;
        }

        private static int Gray(byte[] pixels, int width, int x, int y)
        {
            int index = (y * width + x) * 4;
            return (pixels[index] + pixels[index + 1] * 2 + pixels[index + 2]) / 4;
        }

        private static int Scale(int dpi, int value) { return (value * dpi + 48) / 96; }
    }
}
