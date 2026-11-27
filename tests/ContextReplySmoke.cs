using System;
using System.Diagnostics;
using System.Text;
using System.Threading;

namespace WechatAi
{
    internal static class ContextReplySmoke
    {
        private static ChatMessage Them(string text) { return new ChatMessage(ChatCueDirection.Incoming, text); }
        private static ChatMessage Me(string text) { return new ChatMessage(ChatCueDirection.Outgoing, text); }

        [STAThread]
        private static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            int failures = 0;
            const string versionQuestion = "那我就按你刚才说的发，可以吗？";
            ChatMessage[] revised = { Them("初版和修订版都整理好了。"), Me("先发11月修订版，初版暂时不用。"), Them(versionQuestion) };
            ChatMessage[] original = { Them("初版和修订版都整理好了。"), Me("先发10月初版，修订版暂时不用。"), Them(versionQuestion) };
            ChatMessage[] meeting = { Them("周三和周四，你哪天适合开会？"), Me("周三下午三点我可以，周四有安排。"), Them("那就定那会儿？") };
            ChatMessage[] pending = { Them("周三和周四，你哪天适合开会？"), Me("周三下午三点可能可以，我先看下安排。"), Them("那就定那会儿？") };
            failures += Assert("版本听从我的前文", SuggestionEngine.ReplyToConfirmedReference(revised), "11月修订版");
            failures += Assert("同一句末尾，不同前文", SuggestionEngine.ReplyToConfirmedReference(original), "10月初版");
            failures += Assert("已确认时间", SuggestionEngine.ReplyToConfirmedReference(meeting), "周三下午三点");
            failures += Assert("未确认时间先确认", SuggestionEngine.ReplyToConfirmedReference(pending), "先确认");
            if (SuggestionEngine.UsesKnownReferences("那就定周五。", meeting) ||
                SuggestionEngine.UsesKnownReferences("请发 V27。", revised) ||
                !SuggestionEngine.UsesKnownReferences("就定星期三。", meeting))
            { Console.Error.WriteLine("FAIL: newly invented references"); failures++; }
            if (!Assistant.SameIncoming("那我就按你刚才说的发，可以吗?", "那我就按你刚才说的发， 可以吗？") ||
                Assistant.SameIncoming("周四开会吗？", "周三开会吗？"))
            { Console.Error.WriteLine("FAIL: acceptance anchor recheck"); failures++; }
            string roleOrder = LocalModel.FormatConversation(revised, true);
            if (!roleOrder.StartsWith("对方：初版和修订版") || !roleOrder.Contains("\n我：先发11月修订版") ||
                !roleOrder.EndsWith("对方：" + versionQuestion))
            {
                Console.Error.WriteLine("FAIL: model speaker or turn ordering");
                failures++;
            }
            if (Array.IndexOf(args, "--rules-only") >= 0) return failures;

            using (var model = new LocalModel())
            {
                if (!model.Available) return failures + 1;
                var timer = Stopwatch.StartNew();
                model.WarmUp();
                failures += RunModel(model, "中文修订版", revised, "修订版", timer);
                failures += RunModel(model, "中文初版", original, "初版", null);
                failures += RunModel(model, "中文约时间", meeting, "周三", null);
                const string send = "Should I send the one you mentioned?";
                ChatMessage[] pdf = { Them("I have both the clean Word copy and the annotated PDF."), Me("Please send me the annotated PDF. I need to see the comments."), Them(send) };
                ChatMessage[] word = { Them("I have both the clean Word copy and the annotated PDF."), Me("Please send me the clean Word copy. I only need the final text."), Them(send) };
                failures += RunModel(model, "English annotated PDF", pdf, "annotated PDF", null);
                failures += RunModel(model, "English clean Word", word, "clean Word", null);
            }
            return failures;
        }

        private static int RunModel(LocalModel model, string label, ChatMessage[] turns, string needle, Stopwatch timer)
        {
            timer = timer ?? Stopwatch.StartNew();
            string result = model.GenerateContextReplyAsync(turns, CancellationToken.None).GetAwaiter().GetResult();
            return Assert(label + " (" + timer.ElapsedMilliseconds + " ms)", result, needle);
        }

        private static int Assert(string label, string result, string expected)
        {
            bool match = result != null && result.IndexOf(expected, StringComparison.OrdinalIgnoreCase) >= 0;
            Console.WriteLine("{0} {1}: {2}", match ? "PASS" : "FAIL", label, result ?? "<empty>");
            return match ? 0 : 1;
        }
    }
}
