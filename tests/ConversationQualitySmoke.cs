using System;
using System.Text;

namespace WechatAi
{
    internal static class ConversationQualitySmoke
    {
        private static ChatMessage Them(string text, bool supporting = false)
        {
            return new ChatMessage(ChatCueDirection.Incoming, text, supporting);
        }

        private static ChatMessage Me(string text)
        {
            return new ChatMessage(ChatCueDirection.Outgoing, text);
        }

        private static int Main()
        {
            Console.OutputEncoding = Encoding.UTF8;
            int failures = 0;
            string invitation = "发奖金啦 我请你吃啊";
            ChatMessage[] options = { Them("银杏广场那家"), Them("河边那家我看看"),
                Them("[位置] 小馆(银杏广场…", true), Them(invitation) };
            ChatMessage[] different = { Them("北岸广场那个"), Them("城东我看看"),
                Them("[位置] 小馆(北岸广场店)", true), Them(invitation) };
            failures += Check("dinner offer and tentative place", SuggestionEngine.ReplyToMealInvitation(invitation, options, null),
                "银杏广场那家？");
            failures += Check("same invitation in another conversation", SuggestionEngine.ReplyToMealInvitation(invitation, different, null),
                "北岸广场那家？");
            failures += Check("style cue from a selected example",
                SuggestionEngine.ReplyToMealInvitation(invitation, options, new[] { "常用开头「哈哈」" }), "哈哈好呀");
            failures += Check("date provided without time",
                SuggestionEngine.ReplyToMealInvitation("周三我请你吃饭！", null, null), "几点方便");
            failures += Check("provided time awaits schedule confirmation",
                SuggestionEngine.ReplyToMealInvitation("周三七点我请你吃饭！", null, null), "看看安排");
            failures += Check("earlier topic across my outgoing message does not set the restaurant",
                SuggestionEngine.ReplyToMealInvitation(invitation,
                    new[] { Them("银杏广场那个"), Me("先聊下一件事吧"), Them(invitation) }, null), "去哪家");
            failures += Check("my confirmed plan takes precedence over alternatives",
                SuggestionEngine.ReplyToConfirmedReference(new[] {
                    Them("下午三点或者四点？"), Me("下午四点可以，三点有会。"), Them("那就定你说的时间？"),
                    Them("[位置] 星河会议室", true) }), "下午四点");
            if (SuggestionEngine.ReplyToMealInvitation("我今天不能请你吃饭了", null, null) != null ||
                SuggestionEngine.ForUnreadableChat(ChatCueDirection.Incoming, null) != null)
            {
                Console.Error.WriteLine("FAIL negative invitation or unreadable media");
                failures++;
            }
            return failures;
        }

        private static int Check(string label, string result, string expected)
        {
            bool passed = result != null && result.Contains(expected);
            Console.WriteLine("{0} {1}: {2}", passed ? "PASS" : "FAIL", label, result ?? "<empty>");
            return passed ? 0 : 1;
        }
    }
}
