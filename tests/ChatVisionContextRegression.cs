using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Threading;

namespace WechatAi
{
    internal static class ChatVisionContextRegression
    {
        private static readonly string[] Messages =
        {
            "预算请用深圳工厂方案。",
            "收到，报价里含税了吗？",
            "报价已经含税了。",
            "交付时间还有多久？",
            "下周三下午可以交付。",
            "好，请采用蓝色版本。",
            "蓝色版本还缺一张图。",
            "我可以把示意图发过去。",
            "麻烦发一下最新版。",
            "我正在核对最终格式。",
            "这次每页需要预留编号。",
            "我把这个要求记下了。"
        };

        [STAThread]
        private static int Main()
        {
            int failures = 0;
            failures += Verify(96, false, 11);
            failures += Verify(144, false, 12);
            failures += Verify(96, true, 9);
            failures += Verify(144, false, 9, 250);
            return failures;
        }

        private static int Verify(int dpi, bool dark, int count, int lightBackground = 247)
        {
            Func<int, int> px = n => (n * dpi + 48) / 96;
            using (var image = new Bitmap(px(1040), px(695), PixelFormat.Format32bppRgb))
            using (var graphics = Graphics.FromImage(image))
            using (var incoming = new SolidBrush(dark ? Color.FromArgb(52, 52, 52) : Color.White))
            using (var outgoing = new SolidBrush(dark ? Color.FromArgb(69, 163, 109) : Color.FromArgb(153, 238, 111)))
            using (var font = new Font("Microsoft YaHei UI", px(15), GraphicsUnit.Pixel))
            {
                graphics.Clear(dark ? Color.FromArgb(29, 29, 29) : Color.FromArgb(lightBackground, lightBackground, lightBackground));
                graphics.DrawString("11:25", font, Brushes.Gray, px(500), px(320));
                for (int index = 0; index < count; index++)
                {
                    int x = index % 2 == 0 ? 54 : 1040 - 54 - 252;
                    int y = 31 + index * 52;
                    graphics.FillRectangle(index % 2 == 0 ? incoming : outgoing, px(x), px(y), px(252), px(34));
                    graphics.DrawString(Messages[index], font, dark && index % 2 == 0 ? Brushes.White : Brushes.Black,
                        px(x + 11), px(y + 7));
                    graphics.FillRectangle(Brushes.Gold, px(index % 2 == 0 ? 10 : 1040 - 37),
                        px(y), px(27), px(28));
                }

                var timer = Stopwatch.StartNew();
                ChatCue cue = ChatContext.InspectAsync(image, dpi, CancellationToken.None).GetAwaiter().GetResult();
                bool outgoingLatest = count % 2 == 0;
                bool matches = cue.HasView && cue.Messages.Length == 8 &&
                    (outgoingLatest ? cue.Text == null && cue.Signature == 0
                        : Near(cue.Text, Messages[count - 1], dpi) && cue.Signature != 0) &&
                    cue.Direction == (outgoingLatest ? ChatCueDirection.Outgoing : ChatCueDirection.Incoming);

                for (int index = 0; index < cue.Messages.Length; index++)
                {
                    int original = count - 8 + index;
                    ChatMessage message = cue.Messages[index];
                    bool expectedIncoming = original % 2 == 0;
                    if (original < 0 || message.Direction !=
                        (expectedIncoming ? ChatCueDirection.Incoming : ChatCueDirection.Outgoing) ||
                        !Near(message.Text, Messages[original], dpi))
                    {
                        Console.WriteLine("Mismatch: {0} {1}", message.Direction, message.Text);
                        matches = false;
                    }
                }

                Console.WriteLine("{0} {1}% DPI {2} visible, {3} retained, {4} ms: {5}",
                    dark ? "dark" : "light", 100 * dpi / 96, count, cue.Messages.Length, timer.ElapsedMilliseconds,
                    matches ? "PASS" : "FAIL");
                return matches ? 0 : 1;
            }
        }

        private static bool Near(string actual, string expected, int dpi)
        {
            if (actual == null) return false;
            actual = actual.TrimEnd('。', '.');
            expected = expected.TrimEnd('。', '.');
            if (dpi >= 144) return actual == expected;

            var edits = new int[actual.Length + 1, expected.Length + 1];
            for (int i = 0; i <= actual.Length; i++) edits[i, 0] = i;
            for (int i = 0; i <= expected.Length; i++) edits[0, i] = i;
            for (int a = 1; a <= actual.Length; a++)
                for (int e = 1; e <= expected.Length; e++)
                    edits[a, e] = Math.Min(Math.Min(edits[a - 1, e], edits[a, e - 1]) + 1,
                        edits[a - 1, e - 1] + (actual[a - 1] == expected[e - 1] ? 0 : 1));
            return edits[actual.Length, expected.Length] <= Math.Max(1, expected.Length / 3);
        }
    }
}
