using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WechatAi
{
    internal sealed class GhostOverlay : Form
    {
        private const int WsExLayered = 0x00080000;
        private const int WsExNoActivate = 0x08000000;
        private const int WsExToolWindow = 0x00000080;
        private const int WsExTransparent = 0x00000020;
        private const uint AlphaBlend = 2;
        private const uint NoActivate = 0x0010;
        private const uint ShowWindow = 0x0040;
        private static readonly IntPtr Topmost = new IntPtr(-1);

        internal GhostOverlay()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams settings = base.CreateParams;
                settings.ExStyle |= WsExLayered | WsExNoActivate | WsExToolWindow | WsExTransparent;
                return settings;
            }
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x84)
            {
                message.Result = new IntPtr(-1);
                return;
            }
            if (message.Msg == 0x21)
            {
                message.Result = new IntPtr(3);
                return;
            }
            base.WndProc(ref message);
        }

        internal bool Present(IntPtr target, Rectangle editor, Point centerLeft, string text, bool tabHint)
        {
            bool painted = TryPresent(target, editor, centerLeft, text, tabHint);
            if (!painted)
                Hide();
            return painted;
        }

        private bool TryPresent(IntPtr target, Rectangle editor, Point centerLeft, string text, bool tabHint)
        {
            if (string.IsNullOrWhiteSpace(text) || text.IndexOfAny(new[] { '\r', '\n' }) >= 0)
                return false;

            Rectangle available = Rectangle.Intersect(editor, Native.Bounds(target));
            available.Intersect(Screen.FromPoint(centerLeft).WorkingArea);
            if (!available.Contains(centerLeft))
                return false;

            int inset = Pixels(target, 5);
            int textWidth = available.Right - centerLeft.X - inset;
            int lineHeight = Pixels(target, 21);
            int top = Math.Max(available.Top, centerLeft.Y - lineHeight / 2);
            int badgeWidth = Pixels(target, 32);
            int badgeGap = Pixels(target, 8);
            bool dark = IsDark(available);
            using (var font = new Font("Microsoft YaHei UI", Pixels(target, 14), GraphicsUnit.Pixel))
            using (var badgeFont = new Font("Segoe UI", Pixels(target, 10), GraphicsUnit.Pixel))
            using (var metrics = new Bitmap(1, 1))
            using (Graphics measure = Graphics.FromImage(metrics))
            using (StringFormat format = StringFormat.GenericTypographic)
            {
                format.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
                measure.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                string first = text, second = null;
                int firstWidth = MeasureWidth(measure, font, format, first);
                if (firstWidth > textWidth)
                {
                    if (top + lineHeight * 2 > available.Bottom)
                        return false;
                    int split = FindSplit(measure, font, format, text, textWidth);
                    if (split <= 0)
                        return false;
                    first = text.Substring(0, split);
                    second = text.Substring(split);
                    firstWidth = MeasureWidth(measure, font, format, first);
                    if (firstWidth > textWidth || MeasureWidth(measure, font, format, second) > textWidth)
                        return false;
                }

                int lastWidth = second == null ? firstWidth : MeasureWidth(measure, font, format, second);
                bool showBadge = tabHint && lastWidth + badgeGap + badgeWidth <= textWidth;
                int width = Math.Max(firstWidth, lastWidth + (showBadge ? badgeGap + badgeWidth : 0)) + inset;
                int height = second == null ? lineHeight : lineHeight * 2;
                if (top + height > available.Bottom)
                    return false;

                var bounds = new Rectangle(centerLeft.X, top, width, height);
                return PaintLayer(bounds, delegate(Graphics graphics)
                {
                    graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    float y = (lineHeight - font.GetHeight(graphics)) / 2;
                    using (var ink = new SolidBrush(dark ? Color.FromArgb(130, 222, 228, 233) : Color.FromArgb(120, 76, 85, 96)))
                    {
                        graphics.DrawString(first, font, ink, 0f, y, format);
                        if (second != null)
                            graphics.DrawString(second, font, ink, 0f, y + lineHeight, format);
                    }
                    if (showBadge)
                    {
                        int badgeHeight = Pixels(target, 15);
                        int badgeY = (second == null ? 0 : lineHeight) + (lineHeight - badgeHeight) / 2;
                        var badge = new Rectangle(lastWidth + badgeGap, badgeY, badgeWidth, badgeHeight);
                        DrawBadge(graphics, badge, badgeFont, dark);
                    }
                });
            }
        }

        private static int FindSplit(Graphics measure, Font font, StringFormat format, string text, int width)
        {
            int[] offsets = StringInfo.ParseCombiningCharacters(text);
            int lastFit = 0, wordEnd = 0;
            // Prefer a word break, with a text-element boundary available for unspaced Chinese.
            foreach (int offset in offsets)
            {
                if (offset == 0)
                    continue;
                if (MeasureWidth(measure, font, format, text.Substring(0, offset)) > width)
                    break;
                lastFit = offset;
                if (char.IsWhiteSpace(text[offset - 1]))
                    wordEnd = offset;
            }
            return wordEnd >= lastFit * 3 / 4 ? wordEnd : lastFit;
        }

        private static int MeasureWidth(Graphics graphics, Font font, StringFormat format, string text)
        {
            return (int)Math.Ceiling(graphics.MeasureString(text, font, int.MaxValue, format).Width);
        }

        private static int Pixels(IntPtr target, int value)
        {
            return Math.Max(1, Assistant.Scale(target, value));
        }

        private static bool IsDark(Rectangle editor)
        {
            IntPtr dc = GetDC(IntPtr.Zero);
            if (dc == IntPtr.Zero)
                return false;
            try
            {
                uint color = GetPixel(dc, editor.Right - Math.Max(1, editor.Width / 8), editor.Top + Math.Min(editor.Height / 3, 24));
                if (color == uint.MaxValue)
                    return false;
                int red = (int)(color & 255), green = (int)((color >> 8) & 255), blue = (int)((color >> 16) & 255);
                return red * 3 + green * 6 + blue < 1240;
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, dc);
            }
        }

        private static void DrawBadge(Graphics graphics, Rectangle bounds, Font font, bool dark)
        {
            int curve = Math.Max(3, bounds.Height / 2);
            using (var shape = new GraphicsPath())
            {
                shape.AddArc(bounds.Left, bounds.Top, curve, curve, 180, 90);
                shape.AddArc(bounds.Right - curve - 1, bounds.Top, curve, curve, 270, 90);
                shape.AddArc(bounds.Right - curve - 1, bounds.Bottom - curve - 1, curve, curve, 0, 90);
                shape.AddArc(bounds.Left, bounds.Bottom - curve - 1, curve, curve, 90, 90);
                shape.CloseFigure();
                using (var fill = new SolidBrush(dark ? Color.FromArgb(44, 180, 192, 204) : Color.FromArgb(31, 127, 141, 157)))
                    graphics.FillPath(fill, shape);
                using (var outline = new Pen(dark ? Color.FromArgb(62, 206, 216, 224) : Color.FromArgb(50, 113, 124, 136)))
                    graphics.DrawPath(outline, shape);
            }
            using (var label = new SolidBrush(dark ? Color.FromArgb(157, 223, 229, 235) : Color.FromArgb(151, 77, 87, 99)))
            using (var centered = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                graphics.DrawString("Tab", font, label, bounds, centered);
        }

        private bool PaintLayer(Rectangle position, Action<Graphics> paint)
        {
            IntPtr screen = GetDC(IntPtr.Zero);
            if (screen == IntPtr.Zero)
                return false;
            IntPtr memory = IntPtr.Zero, dib = IntPtr.Zero, previous = IntPtr.Zero;
            try
            {
                memory = CreateCompatibleDC(screen);
                if (memory == IntPtr.Zero)
                    return false;
                var info = new BitmapInfo
                {
                    Size = (uint)Marshal.SizeOf(typeof(BitmapInfo)),
                    Width = position.Width,
                    Height = -position.Height,
                    Planes = 1,
                    BitsPerPixel = 32
                };
                IntPtr pixels;
                dib = CreateDIBSection(screen, ref info, 0, out pixels, IntPtr.Zero, 0);
                if (dib == IntPtr.Zero || pixels == IntPtr.Zero)
                    return false;
                previous = SelectObject(memory, dib);
                if (previous == IntPtr.Zero || previous == new IntPtr(-1))
                    return false;
                using (var surface = new Bitmap(position.Width, position.Height, position.Width * 4, PixelFormat.Format32bppPArgb, pixels))
                using (Graphics graphics = Graphics.FromImage(surface))
                {
                    graphics.Clear(Color.Transparent);
                    paint(graphics);
                    graphics.Flush(FlushIntention.Sync);
                }

                var destination = new Point(position.X, position.Y);
                var source = Point.Empty;
                var size = position.Size;
                var blend = new Blend { ConstantAlpha = 255, Format = 1 };
                if (!Visible)
                    Bounds = position;
                if (!UpdateLayeredWindow(Handle, screen, ref destination, ref size, memory, ref source, 0, ref blend, AlphaBlend))
                    return false;
                if (!Visible)
                    Show();
                return Native.SetWindowPos(Handle, Topmost, position.X, position.Y, position.Width, position.Height, NoActivate | ShowWindow);
            }
            finally
            {
                if (memory != IntPtr.Zero)
                {
                    if (previous != IntPtr.Zero && previous != new IntPtr(-1)) SelectObject(memory, previous);
                    DeleteDC(memory);
                }
                if (dib != IntPtr.Zero) DeleteObject(dib);
                ReleaseDC(IntPtr.Zero, screen);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Blend
        {
            internal byte Operation, Flags, ConstantAlpha, Format;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BitmapInfo
        {
            internal uint Size;
            internal int Width, Height;
            internal ushort Planes, BitsPerPixel;
            internal uint Compression, ImageSize;
            internal int HorizontalResolution, VerticalResolution;
            internal uint ColorsUsed, ImportantColors;
        }

        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UpdateLayeredWindow(IntPtr window, IntPtr destDc, ref Point dest, ref Size size,
            IntPtr sourceDc, ref Point source, uint key, ref Blend blend, uint flags);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr value);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr value);
        [DllImport("gdi32.dll")] private static extern uint GetPixel(IntPtr dc, int x, int y);
        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfo info, uint colors, out IntPtr pixels,
            IntPtr section, uint offset);
    }
}
