using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace WechatAi
{
    internal enum ChatCueDirection
    {
        Unknown,
        Incoming,
        Outgoing
    }

    internal sealed class ChatMessage
    {
        internal readonly ChatCueDirection Direction;
        internal readonly string Text;
        internal readonly bool IsSupporting;

        internal ChatMessage(ChatCueDirection direction, string text, bool isSupporting = false)
        {
            Direction = direction;
            Text = text;
            IsSupporting = isSupporting;
        }
    }

    internal sealed class ChatCue
    {
        private static readonly ChatMessage[] EmptyMessages = new ChatMessage[0];
        internal readonly bool HasView;
        internal readonly ChatCueDirection Direction;
        internal readonly string Text;
        internal readonly int Signature;
        internal readonly string ReplyText;
        internal readonly string LatestText;
        internal readonly int LatestSignature;
        internal readonly ChatMessage[] Messages;

        internal ChatCue(bool hasView, ChatCueDirection direction, string text, int signature,
            ChatMessage[] messages = null, string latestText = null, int latestSignature = 0, string replyText = null)
        {
            HasView = hasView;
            Direction = direction;
            Text = text;
            Signature = signature;
            ReplyText = replyText ?? latestText;
            Messages = messages ?? EmptyMessages;
            LatestText = latestText;
            LatestSignature = latestSignature;
        }
    }

    internal static class ChatContext
    {
        private const int VisibleHeight = 720;
        private const int MaxMessages = 8;
        private const int MaxCandidates = 12;
        private const int MaxMessageChars = 420;
        private const int MaxContextChars = 1500;
        private const int OcrBatchSize = 3;
        private static readonly Regex Space = new Regex(@"[\p{Cc}\p{Cf}\s]+");
        private static readonly Regex HasWords = new Regex(@"[\p{L}\p{N}]");
        private static readonly Regex MediaLabel = new Regex(
            @"^(?:[\[【(（](?:图片|动画表情|表情|语音|视频|通话|文件|位置|链接|photo|image|sticker|voice)[\]】)）]|动画表情|sticker)$",
            RegexOptions.IgnoreCase);
        private static readonly Regex LocationAddress = new Regex(
            @"(?:[省市][^\d]{1,18}(?:区|县|路|街|道)|(?:区|县)[^\d]{1,14}(?:路|街|道)|(?:路|街|道)\d{1,6}号)");
        private static readonly Regex LinkDomain = new Regex(
            @"^(?:https?://\S+|(?:[a-z0-9-]+\.)+[a-z]{2,12}(?:/\S*)?)$", RegexOptions.IgnoreCase);

        internal static async Task<ChatCue> ReadAsync(IntPtr window, Rectangle editor, CancellationToken token,
            bool incomingOnly = false)
        {
            token.ThrowIfCancellationRequested();
            int dpi;
            using (Bitmap image = CaptureBand(window, editor, out dpi))
            {
                if (image == null) return new ChatCue(false, ChatCueDirection.Unknown, null, 0);
                return await InspectAsync(image, dpi, token, incomingOnly).ConfigureAwait(false);
            }
        }

        internal static int RecentViewportStamp(IntPtr window, Rectangle editor)
        {
            if (window == IntPtr.Zero || editor.IsEmpty || Native.GetForegroundWindow() != window) return 0;
            uint windowDpi = Native.GetDpiForWindow(window);
            int dpi = windowDpi == 0 ? 96 : (int)windowDpi;
            Rectangle bounds = Native.Bounds(window);
            int margin = Scale(dpi, 34);
            var band = Rectangle.FromLTRB(editor.Left + margin,
                Math.Max(bounds.Top + Scale(dpi, 75), editor.Top - Scale(dpi, 240)),
                editor.Right - margin, editor.Top - Scale(dpi, 6));
            if (band.Width < Scale(dpi, 215) || band.Height < Scale(dpi, 36) ||
                !bounds.Contains(band) || !Screen.FromRectangle(band).Bounds.Contains(band)) return 0;

            int width = Math.Min(band.Width / 2, Scale(dpi, 128));
            var left = new Rectangle(band.Left, band.Top, width, band.Height);
            var right = new Rectangle(band.Right - width, band.Top, width, band.Height);
            foreach (Rectangle strip in new[] { left, right })
            {
                if (!TargetAt(window, new Point(strip.Left + 1, strip.Top + 1)) ||
                    !TargetAt(window, new Point(strip.Right - 2, strip.Bottom - 2)) ||
                    !TargetAt(window, new Point(strip.Left + strip.Width / 2, strip.Top + strip.Height / 2)))
                    return 0;
            }

            try
            {
                using (var image = new Bitmap(width * 2, band.Height, PixelFormat.Format32bppRgb))
                {
                    using (Graphics graphics = Graphics.FromImage(image))
                    {
                        graphics.CopyFromScreen(left.Location, Point.Empty, left.Size, CopyPixelOperation.SourceCopy);
                        graphics.CopyFromScreen(right.Location, new Point(width, 0), right.Size, CopyPixelOperation.SourceCopy);
                    }
                    return Native.GetForegroundWindow() == window ? SampledStamp(image, Scale(dpi, 8)) : 0;
                }
            }
            catch (Win32Exception) { return 0; }
            catch (ArgumentException) { return 0; }
            catch (ExternalException) { return 0; }
        }

        private static int SampledStamp(Bitmap image, int step)
        {
            var area = new Rectangle(0, 0, image.Width, image.Height);
            var row = new byte[image.Width * 4];
            BitmapData data = image.LockBits(area, ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            try
            {
                unchecked
                {
                    int hash = image.Width * 37 + image.Height;
                    for (int y = step / 2; y < image.Height; y += step)
                    {
                        Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, row.Length);
                        for (int x = step / 2; x < image.Width; x += step)
                        {
                            int i = x * 4;
                            hash = hash * 31 + (row[i + 2] << 16 | row[i + 1] << 8 | row[i]);
                        }
                    }
                    return hash == 0 ? 1 : hash;
                }
            }
            finally { image.UnlockBits(data); }
        }

        internal static int CurrentMessageSignature(IntPtr window, Rectangle editor, ChatCueDirection direction)
        {
            int dpi;
            using (Bitmap image = CaptureBand(window, editor, out dpi))
            {
                if (image == null) return 0;
                var pixels = new Pixels(image);
                List<Bubble> bubbles = FindBubbles(pixels, dpi);
                if (bubbles.Count == 0) return 0;
                Bubble latest = bubbles[bubbles.Count - 1];
                return latest.Direction == direction
                    ? pixels.Signature(latest.Bounds, Scale(dpi, 3)) : 0;
            }
        }

        internal static async Task<string> ReadLatestMessageAsync(IntPtr window, Rectangle editor,
            ChatCueDirection direction, CancellationToken token)
        {
            int dpi;
            using (Bitmap image = CaptureBand(window, editor, out dpi))
            {
                if (image == null) return null;
                var pixels = new Pixels(image);
                List<Bubble> bubbles = FindBubbles(pixels, dpi);
                if (bubbles.Count == 0) return null;
                Bubble latest = bubbles[bubbles.Count - 1];
                if (latest.Direction != direction || latest.IsMedia) return null;
                BubbleReading reading = await ReadBubbleAsync(image, latest.Bounds, dpi, token).ConfigureAwait(false);
                return reading == null || reading.Supporting ? null : reading.Text;
            }
        }

        private static Bitmap CaptureBand(IntPtr window, Rectangle editor, out int dpi)
        {
            dpi = 96;
            if (window == IntPtr.Zero || editor.IsEmpty || Native.GetForegroundWindow() != window) return null;

            uint windowDpi = Native.GetDpiForWindow(window);
            if (windowDpi != 0) dpi = (int)windowDpi;
            Rectangle bounds = ComposerLayout.VisibleFrame(window);
            Rectangle band = Rectangle.Empty;
            foreach (int logicalHeight in new[] { VisibleHeight, 380, 235 })
            {
                Rectangle candidate = Rectangle.FromLTRB(editor.Left + Scale(dpi, 6),
                    Math.Max(bounds.Top + Scale(dpi, 75), editor.Top - Scale(dpi, logicalHeight)),
                    editor.Right - Scale(dpi, 6), editor.Top - Scale(dpi, 3));
                if (candidate.Width >= Scale(dpi, 300) && candidate.Height >= Scale(dpi, 40) &&
                    bounds.Contains(candidate) &&
                    TargetAt(window, new Point(candidate.Left + 2, candidate.Top + 2)) &&
                    TargetAt(window, new Point(candidate.Right - 2, candidate.Top + 2)) &&
                    TargetAt(window, new Point(candidate.Left + 2, candidate.Bottom - 2)) &&
                    TargetAt(window, new Point(candidate.Right - 2, candidate.Bottom - 2)) &&
                    TargetAt(window, new Point(candidate.Left + candidate.Width / 2, candidate.Top + candidate.Height / 2)))
                {
                    band = candidate;
                    break;
                }
            }
            if (band.IsEmpty) return null;

            var image = new Bitmap(band.Width, band.Height, PixelFormat.Format32bppRgb);
            try
            {
                using (Graphics graphics = Graphics.FromImage(image))
                    graphics.CopyFromScreen(band.Location, Point.Empty, band.Size, CopyPixelOperation.SourceCopy);
                if (Native.GetForegroundWindow() == window) return image;
            }
            catch (Win32Exception) { }
            catch (ArgumentException) { }
            image.Dispose();
            return null;
        }

        internal static async Task<ChatCue> InspectAsync(Bitmap image, int dpi, CancellationToken token,
            bool incomingOnly = false)
        {
            token.ThrowIfCancellationRequested();
            if (image == null || dpi < 1 || image.Width < Scale(dpi, 300) || image.Height < Scale(dpi, 40))
                return new ChatCue(false, ChatCueDirection.Unknown, null, 0);
            var pixels = new Pixels(image);
            List<Bubble> bubbles = FindBubbles(pixels, dpi);
            if (bubbles.Count == 0) return new ChatCue(true, ChatCueDirection.Unknown, null, 0);

            int last = bubbles.Count - 1;
            Bubble latest = bubbles[last];
            if (incomingOnly && latest.Direction != ChatCueDirection.Incoming)
                return new ChatCue(true, latest.Direction, null, 0);

            int latestSignature = pixels.Signature(latest.Bounds, Scale(dpi, 3));
            int signature = latest.Direction == ChatCueDirection.Incoming ? latestSignature : 0;
            string replyText = null;
            string latestText = null;
            int remaining = MaxContextChars;
            var messages = new List<ChatMessage>();
            int newest = last;
            int oldest = Math.Max(0, bubbles.Count - MaxCandidates);
            bool inLatestRun = true;
            while (newest >= oldest && messages.Count < MaxMessages && remaining > 0)
            {
                token.ThrowIfCancellationRequested();
                int batchSize = Math.Min(OcrBatchSize, newest - oldest + 1);
                var batch = new Task<BubbleReading>[batchSize];
                for (int index = 0; index < batchSize; index++)
                {
                    Bubble candidate = bubbles[newest - index];
                    batch[index] = candidate.IsMedia ? Task.FromResult<BubbleReading>(null)
                        : ReadBubbleAsync(image, candidate.Bounds, dpi, token);
                }
                BubbleReading[] results = await Task.WhenAll(batch).ConfigureAwait(false);
                for (int index = 0; index < batchSize && messages.Count < MaxMessages && remaining > 0; index++)
                {
                    int position = newest - index;
                    Bubble bubble = bubbles[position];
                    inLatestRun &= bubble.Direction == latest.Direction;
                    BubbleReading reading = results[index];
                    if (reading == null) continue;
                    string text = reading.Text;
                    if (position == last && !reading.Supporting) latestText = text;
                    if (inLatestRun && replyText == null && !reading.Supporting) replyText = text;
                    if (text.Length > remaining)
                    {
                        remaining = 0;
                        break;
                    }
                    remaining -= text.Length;
                    messages.Add(new ChatMessage(bubble.Direction, text, reading.Supporting));
                }
                newest -= batchSize;
            }
            messages.Reverse();
            string anchor = latest.Direction == ChatCueDirection.Incoming ? replyText : null;
            return new ChatCue(true, latest.Direction, anchor, signature, messages.ToArray(), latestText,
                latestSignature, replyText);
        }

        private static async Task<BubbleReading> ReadBubbleAsync(Bitmap image, Rectangle crop, int dpi,
            CancellationToken token)
        {
            bool cardSize = crop.Height >= Scale(dpi, 60) && crop.Width >= Scale(dpi, 140);
            if (crop.Height >= Scale(dpi, 28) && crop.Width >= Scale(dpi, 28))
                crop.Inflate(-Scale(dpi, 2), -Scale(dpi, 1));
            string text;
            using (Bitmap cropped = image.Clone(crop, PixelFormat.Format32bppRgb))
            {
                try { text = await ComposerOcr.ReadAsync(cropped, token).ConfigureAwait(false); }
                catch (ExternalException) { return null; }
            }

            return InterpretReading(text, cardSize);
        }

        private static BubbleReading InterpretReading(string raw, bool cardSize)
        {
            string text = Space.Replace(raw ?? string.Empty, " ").Trim();
            if (!HasWords.IsMatch(text) || MediaLabel.IsMatch(text.Replace(" ", ""))) return null;
            if (cardSize)
            {
                string[] lines = raw.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                for (int index = 1; index < Math.Min(3, lines.Length); index++)
                {
                    string detail = Space.Replace(lines[index], " ").Trim();
                    string prefix = LocationAddress.IsMatch(detail.Replace(" ", "")) ? "[位置] "
                        : LinkDomain.IsMatch(detail) ? "[链接] " : null;
                    if (prefix == null) continue;
                    string title = Space.Replace(lines[0], " ").Trim();
                    if (HasWords.IsMatch(title) && title.Length <= 120)
                        return new BubbleReading(prefix + title, true);
                }
            }

            if (text.Length <= MaxMessageChars) return new BubbleReading(text);
            int limit = MaxMessageChars - 1;
            if (char.IsHighSurrogate(text[limit - 1])) limit--;
            return new BubbleReading(text.Substring(0, limit).TrimEnd() + "…");
        }

        private sealed class BubbleReading
        {
            internal readonly string Text;
            internal readonly bool Supporting;

            internal BubbleReading(string text, bool supporting = false)
            {
                Text = text;
                Supporting = supporting;
            }
        }

        private static bool TargetAt(IntPtr window, Point point)
        {
            return Native.GetAncestor(Native.WindowFromPoint(point), 2) == window;
        }

        private static int Scale(int dpi, int value) { return Math.Max(1, (value * dpi + 48) / 96); }

        private static List<Bubble> FindBubbles(Pixels pixels, int dpi)
        {
            int background = pixels.Background(Scale(dpi, 11));
            var bubbles = new List<Bubble>();
            FindSide(pixels, dpi, false, background, bubbles);
            FindSide(pixels, dpi, true, background, bubbles);
            FindMediaSide(pixels, dpi, false, background, bubbles);
            FindMediaSide(pixels, dpi, true, background, bubbles);
            bubbles.Sort((left, right) =>
            {
                int order = left.Bounds.Bottom.CompareTo(right.Bounds.Bottom);
                return order != 0 ? order : right.Direction.CompareTo(left.Direction);
            });
            return bubbles;
        }

        private static void FindMediaSide(Pixels pixels, int dpi, bool right, int background, List<Bubble> bubbles)
        {
            // A photo or sticker can begin on the text rail without a solid bubble fill.
            // Look for an opaque rectangle aligned with a separate avatar on the same side.
            int inset = Scale(dpi, 5);
            int width = Scale(dpi, 44);
            int minimumHeight = Scale(dpi, 60);
            int maximumHeight = Scale(dpi, 230);
            int sizeStep = Scale(dpi, 3);
            var direction = right ? ChatCueDirection.Outgoing : ChatCueDirection.Incoming;
            for (int offset = Scale(dpi, 41); offset <= Scale(dpi, 96); offset += sizeStep)
            {
                int x = right ? pixels.Width - 1 - offset : offset;
                int towardCenter = right ? -1 : 1;
                int inside = x + towardCenter * width;
                int outside = x - towardCenter * inset;
                int avatar = x - towardCenter * Scale(dpi, 25);
                for (int y = 1; y < pixels.Height - 1; )
                {
                    if (Difference(pixels.At(outside, y), background) > 6 ||
                        Difference(pixels.At(x, y), background) < 11 ||
                        Difference(pixels.At(inside, y), background) < 11) { y++; continue; }
                    int top = y;
                    do { y++; }
                    while (y < pixels.Height - 1 && Difference(pixels.At(outside, y), background) <= 6 &&
                        Difference(pixels.At(x, y), background) >= 11 && Difference(pixels.At(inside, y), background) >= 11);
                    int height = y - top;
                    if (height < minimumHeight || height > maximumHeight || top <= inset ||
                        y >= pixels.Height - 1 || Difference(pixels.At(avatar, top + inset * 2), background) < 11 ||
                        Difference(pixels.At(avatar, y - inset), background) > 6) continue;

                    var bounds = Rectangle.FromLTRB(Math.Min(x, inside), top, Math.Max(x, inside) + 1, y);
                    bool overlapsBubble = bubbles.Exists(bubble => !bubble.IsMedia && bubble.Direction == direction &&
                        bubble.Bounds.IntersectsWith(bounds));
                    if (!overlapsBubble)
                        AddBubble(bubbles, new Bubble(bounds, direction, true));
                }
            }
        }

        private static void FindSide(Pixels pixels, int dpi, bool right, int background, List<Bubble> bubbles)
        {
            int widthMin = Scale(dpi, 21);
            int minHeight = Scale(dpi, 22);
            int maxHeight = Scale(dpi, 218);
            int shoulder = Scale(dpi, 4);
            int stepX = Scale(dpi, 3);
            int edgeMin = Scale(dpi, 32);
            int edgeMax = Scale(dpi, 96);
            var direction = right ? ChatCueDirection.Outgoing : ChatCueDirection.Incoming;
            for (int offset = edgeMin; offset <= edgeMax; offset += stepX)
            {
                int x = right ? pixels.Width - 1 - offset : offset;
                for (int y = 1; y < pixels.Height - 1; )
                {
                    int shade = pixels.At(x, y);
                    if (!LooksLikeBubble(shade, background, right)) { y++; continue; }
                    int top = y;
                    do { y++; }
                    while (y < pixels.Height && Difference(shade, pixels.At(x, y)) <= 4);
                    int height = y - top;
                    if (height < minHeight || height > maxHeight || top < shoulder || y >= pixels.Height) continue;
                    int upperY = top + shoulder;
                    int lowerY = y - 1 - shoulder;
                    int tolerance = Math.Min(5, Difference(shade, background) - 1);
                    int upperLeft = Extent(pixels, x, upperY, -1, shade, tolerance);
                    int upperRight = Extent(pixels, x, upperY, 1, shade, tolerance);
                    int lowerLeft = Extent(pixels, x, lowerY, -1, shade, tolerance);
                    int lowerRight = Extent(pixels, x, lowerY, 1, shade, tolerance);
                    if (Math.Abs(upperLeft - lowerLeft) > Scale(dpi, 10) ||
                        Math.Abs(upperRight - lowerRight) > Scale(dpi, 13)) continue;
                    int left = Math.Min(upperLeft, lowerLeft);
                    int rightEdge = Math.Max(upperRight, lowerRight) + 1;
                    int edge = right ? pixels.Width - rightEdge : left;
                    if (edge < edgeMin || edge > edgeMax || rightEdge - left < widthMin ||
                        rightEdge - left > Math.Min(pixels.Width * 4 / 5, Scale(dpi, 615))) continue;
                    int verifyX = right ? rightEdge - shoulder - 1 : left + shoulder;
                    if (Difference(shade, pixels.At(verifyX, top + height / 2)) > 9) continue;

                    AddBubble(bubbles, new Bubble(Rectangle.FromLTRB(left, top, rightEdge, y), direction));
                }
            }
        }

        private static void AddBubble(List<Bubble> bubbles, Bubble candidate)
        {
            for (int index = 0; index < bubbles.Count; index++)
            {
                Bubble other = bubbles[index];
                if (candidate.Direction != other.Direction) continue;
                Rectangle overlap = Rectangle.Intersect(other.Bounds, candidate.Bounds);
                if (overlap.Height * 3 < Math.Min(other.Bounds.Height, candidate.Bounds.Height) * 2 ||
                    overlap.Width * 2 < Math.Min(other.Bounds.Width, candidate.Bounds.Width)) continue;
                if (candidate.Area > other.Area) bubbles[index] = candidate;
                return;
            }
            bubbles.Add(candidate);
        }

        private static int Extent(Pixels pixels, int x, int y, int direction, int shade, int tolerance)
        {
            int good = x;
            int gap = 0;
            for (int i = x + direction; i > 0 && i < pixels.Width - 1; i += direction)
            {
                if (Difference(shade, pixels.At(i, y)) <= tolerance)
                {
                    gap = 0;
                    good = i;
                }
                else if (++gap > 2) break;
            }
            return good;
        }

        private static bool LooksLikeBubble(int color, int background, bool right)
        {
            int red = (color >> 16) & 255, green = (color >> 8) & 255, blue = color & 255;
            int contrast = Difference(color, background);
            if (right && green - red > 10 && green - blue > 10 && contrast >= 13) return true;
            bool lightIncoming = !right && red >= 249 && green >= 249 && blue >= 249 &&
                red > ((background >> 16) & 255) && green > ((background >> 8) & 255) && blue > (background & 255);
            return Math.Max(red, Math.Max(green, blue)) - Math.Min(red, Math.Min(green, blue)) <= 20 &&
                contrast >= (lightIncoming ? 5 : 7) && contrast <= 75;
        }

        private static int Difference(int a, int b)
        {
            return Math.Max(Math.Abs((a & 255) - (b & 255)),
                Math.Max(Math.Abs(((a >> 8) & 255) - ((b >> 8) & 255)), Math.Abs((a >> 16) - (b >> 16))));
        }

        private sealed class Bubble
        {
            internal readonly Rectangle Bounds;
            internal readonly ChatCueDirection Direction;
            internal readonly bool IsMedia;
            internal int Area { get { return Bounds.Width * Bounds.Height; } }

            internal Bubble(Rectangle bounds, ChatCueDirection direction, bool isMedia = false)
            {
                Bounds = bounds;
                Direction = direction;
                IsMedia = isMedia;
            }
        }

        private sealed class Pixels
        {
            private readonly byte[] data;
            internal readonly int Width;
            internal readonly int Height;

            internal Pixels(Bitmap image)
            {
                Width = image.Width;
                Height = image.Height;
                data = new byte[checked(Width * Height * 4)];
                Rectangle bounds = new Rectangle(0, 0, Width, Height);
                BitmapData buffer = image.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
                try
                {
                    for (int y = 0; y < Height; y++)
                        Marshal.Copy(IntPtr.Add(buffer.Scan0, y * buffer.Stride), data, y * Width * 4, Width * 4);
                }
                finally { image.UnlockBits(buffer); }
            }

            internal int At(int x, int y)
            {
                int index = (y * Width + x) * 4;
                return (data[index + 2] << 16) | (data[index + 1] << 8) | data[index];
            }

            internal int Background(int step)
            {
                var palette = new Dictionary<int, int>();
                int bestCount = 0, result = At(Width / 2, Height / 2);
                for (int y = step; y < Height; y += step)
                {
                    for (int x = Width / 4; x < Width * 3 / 4; x += step * 2)
                    {
                        int color = At(x, y);
                        int count;
                        palette.TryGetValue(color, out count);
                        palette[color] = ++count;
                        if (count > bestCount) { bestCount = count; result = color; }
                    }
                }
                return result;
            }

            internal int Signature(Rectangle area, int step)
            {
                unchecked
                {
                    int hash = 17 + area.Width * 37 + area.Height;
                    for (int y = area.Top + step / 2; y < area.Bottom; y += step)
                        for (int x = area.Left + step / 2; x < area.Right; x += step)
                            hash = hash * 31 + At(x, y);
                    return hash == 0 ? 1 : hash;
                }
            }
        }
    }
}
