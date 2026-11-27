using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace WechatAi
{
    internal static class ReplyHistorySmoke
    {
        private static void Main(string[] args)
        {
            string directory = Path.Combine(args[0], Guid.NewGuid().ToString("N"));
            string store = Path.Combine(directory, "style.bin");
            var history = new ReplyHistory(store);
            history.Clear();
            Directory.CreateDirectory(directory);
            string tsv = Path.Combine(directory, "examples.tsv");
            File.WriteAllText(tsv,
                "incoming\treply\n走，今晚请你吃\t哈哈，到春熙路去找阿桃吧！\n" +
                "明天几点开会，我们的会议是几点？\t收到，我稍后确认一下时间。\n" +
                "哈哈周末你有空吗\t好呀，逛书店去吧。\n" +
                "What time works for our meeting?\tSounds good, I can check.\n" +
                "图里一棵树\t好呀\n", new UTF8Encoding(true));
            Require(history.ImportTsv(tsv) == 4, "import eligible rows only");
            Require(history.ImportTsv(tsv) == 0, "duplicate import");
            Require(Has(history, "我发奖金了 请你吃个饭呀", "哈哈"), "meal lookup");
            Require(!Has(history, "我发奖金了 请你吃个饭呀", "阿桃"), "no old names in hints");
            Require(Has(history, "What time is the meeting?", "Sounds good"), "English and work matching");
            Require(Has(history, "请问几点开会，我们会议时间要改一下", "收到"), "Chinese and work matching");
            Require(!Has(history, "请问几点开会，我们会议时间要改一下", "好呀"), "avoid casual style at work");
            Require(!Has(history, "哈哈周六你有空吗", "收到"), "avoid work style in casual chat");
            Require(history.FindStyleExamples("你周五有空吗").Length == 0, "neutral style has no cross-register hints");
            Require(history.FindStyleExamples("The tree outside is green.").Length == 0, "unknown scenario has no hints");

            var cue = new ChatCue(true, ChatCueDirection.Outgoing, null, 0, new[]
            {
                new ChatMessage(ChatCueDirection.Incoming, "要不要一起喝个咖啡？"),
                new ChatMessage(ChatCueDirection.Incoming, "[位置] 望江街某店", true),
                new ChatMessage(ChatCueDirection.Outgoing, "好啊，哪天？"),
                new ChatMessage(ChatCueDirection.Outgoing, "我想吃蛋糕"),
                new ChatMessage(ChatCueDirection.Incoming, "我请你吃饭啊"),
                new ChatMessage(ChatCueDirection.Incoming, "电视出故障了"),
                new ChatMessage(ChatCueDirection.Outgoing, "收到，我去修"),
                new ChatMessage(ChatCueDirection.Incoming, "谢谢你")
            });
            Require(history.LearnVisible(cue) == 1 && history.LearnVisible(cue) == 0, "visible OCR strict pairing and dedupe");
            byte[] digestStore = File.ReadAllBytes(store);
            byte[] plain = ProtectedData.Unprotect(digestStore,
                Encoding.UTF8.GetBytes("JerryGong.WechatAi.ReplyStyle.2"), DataProtectionScope.CurrentUser);
            string retained = Encoding.UTF8.GetString(plain);
            Require(!retained.Contains("春熙路") && !retained.Contains("要不要一起") && !retained.Contains("I can check"),
                "store contains no raw example strings after decrypting it");
            var reopened = new ReplyHistory(store);
            Require(reopened.Count == 5 && Has(reopened, "我请你喝茶", "哈哈"), "encrypted persistence");
            File.WriteAllText(tsv, "请帮我确认附件\t好的，我对一下。\n第三列错误\t谢谢\t多列", new UTF8Encoding(false));
            try { reopened.ImportTsv(tsv); throw new Exception("accepted malformed import"); }
            catch (InvalidDataException) { }
            Require(reopened.Count == 5, "malformed import is atomic");
            reopened.Clear();
            Require(reopened.Count == 0 && !File.Exists(store), "history clear");
            File.Delete(tsv);
            Directory.Delete(directory);
            Console.WriteLine("Reply history smoke passed.");
        }

        private static bool Has(ReplyHistory history, string incoming, string signal)
        {
            return Array.Exists(history.FindStyleExamples(incoming), hint => hint.Contains(signal));
        }

        private static void Require(bool condition, string check)
        {
            if (!condition) throw new Exception(check);
        }
    }
}
