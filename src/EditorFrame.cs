using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WechatAi
{
    internal sealed class EditorFrame : IDisposable
    {
        internal readonly Rectangle Region;
        internal readonly Bitmap Image;

        private EditorFrame(Rectangle region, Bitmap image)
        {
            Region = region;
            Image = image;
        }

        internal static EditorFrame Capture(IntPtr window, Rectangle editor)
        {
            int inset = Assistant.Scale(window, 8);
            int top = editor.Top + Assistant.Scale(window, 6);
            int bottom = editor.Bottom - Assistant.Scale(window, 41);
            Rectangle area = Rectangle.FromLTRB(editor.Left + inset, top, editor.Right - inset, bottom);
            if (area.Width < Assistant.Scale(window, 100) || area.Height < Assistant.Scale(window, 19) ||
                !Native.Bounds(window).Contains(area) || !Screen.FromRectangle(area).Bounds.Contains(area) ||
                !Native.PointInWindow(window, area.Location) || !Native.PointInWindow(window, new Point(area.Right - 2, area.Bottom - 2)))
                return null;

            var image = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppArgb);
            try
            {
                using (var graphics = Graphics.FromImage(image))
                    graphics.CopyFromScreen(area.Location, Point.Empty, area.Size, CopyPixelOperation.SourceCopy);
                return new EditorFrame(area, image);
            }
            catch (System.ComponentModel.Win32Exception)
            {
                image.Dispose();
                return null;
            }
        }

        internal bool IsBlank(IntPtr window)
        {
            return IsBlank(Image, Assistant.Scale(window, 3));
        }

        internal static bool IsBlank(Bitmap image, int caretWidth)
        {
            int rowBytes = image.Width * 4;
            var row = new byte[rowBytes];
            var area = new Rectangle(0, 0, image.Width, image.Height);
            BitmapData data = image.LockBits(area, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int min = image.Width, max = -1, count = 0;
                for (int y = 0; y < image.Height; y++)
                {
                    Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, rowBytes);
                    int reference = (image.Width - 3) * 4;
                    for (int x = 0; x < image.Width - 5; x++)
                    {
                        int i = x * 4;
                        if (Math.Abs(row[i] - row[reference]) < 28 &&
                            Math.Abs(row[i + 1] - row[reference + 1]) < 28 &&
                            Math.Abs(row[i + 2] - row[reference + 2]) < 28) continue;
                        min = Math.Min(min, x);
                        max = Math.Max(max, x);
                        count++;
                    }
                    if (count >= 8 && max - min + 1 > caretWidth) return false;
                }
                return true;
            }
            finally { image.UnlockBits(data); }
        }

        public void Dispose() { Image.Dispose(); }
    }
}
