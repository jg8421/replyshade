using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Threading;

namespace WechatAi
{
    internal static class FollowUpSmoke
    {
        [STAThread]
        private static int Main()
        {
            using (var image = new Bitmap(1500, 600, PixelFormat.Format32bppRgb))
            using (var canvas = Graphics.FromImage(image))
            using (var tint = new SolidBrush(Color.FromArgb(149, 236, 105)))
            using (var font = new Font("Microsoft YaHei UI", 24, GraphicsUnit.Pixel))
            {
                canvas.Clear(Color.FromArgb(247, 247, 247));
                canvas.FillRectangle(tint, 950, 425, 465, 64);
                canvas.DrawString("我想调整显示字体设置。", font, Brushes.Black, 968, 441);
                ChatCue cue = ChatContext.InspectAsync(image, 144, CancellationToken.None).GetAwaiter().GetResult();
                bool found = cue.HasView && cue.Direction == ChatCueDirection.Outgoing && cue.LatestSignature != 0 &&
                    cue.Text == null && cue.LatestText != null && cue.LatestText.Contains("字体");
                string followUp = found ? SuggestionEngine.SpecificFollowUp(cue.LatestText) : null;
                bool specific = followUp == "具体是从哪个菜单进去设置？";
                Console.WriteLine("Outgoing anchor: {0}; relevant draft: {1}", found ? "PASS" : "FAIL", specific ? "PASS" : "FAIL");
                return found && specific ? 0 : 1;
            }
        }
    }
}
