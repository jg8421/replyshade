using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace WechatAi
{
    internal static class SuggestionEngine
    {
        private static readonly Dictionary<string, string> DraftCompletions =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "好", "的，收到。" },
            { "好的", "，收到。" },
            { "好的，", "收到。" },
            { "好的，收", "到。" },
            { "好的，收到", "。" },
            { "嗯嗯", "，明白了。" },
            { "没问题", "，收到。" },
            { "收", "到，谢谢。" },
            { "收到", "，谢谢。" },
            { "收到，", "谢谢。" },
            { "收到，谢", "谢。" },
            { "了解", "，谢谢。" },
            { "明白", "了，谢谢。" },
            { "明白了", "，谢谢。" },
            { "谢谢", "，辛苦了！" },
            { "谢谢，", "辛苦了！" },
            { "辛苦", "了，谢谢！" },
            { "辛苦了", "，谢谢！" },
            { "我先", "看一下。" },
            { "我先看", "一下。" },
            { "我先确认", "一下。" },
            { "我确认", "一下。" },
            { "我看", "一下。" },
            { "我看下", "哈。" },
            { "我想确认", "一下这个细节。" },
            { "方便", "说一下具体情况吗？" },
            { "方便说", "一下具体情况吗？" },
            { "方便说一下", "具体情况吗？" },
            { "方便发", "我看一下吗？" },
            { "想请教", "一下。" },
            { "想请问", "一下。" },
            { "刚看到", "消息。" },
            { "ok", ", thanks." },
            { "okay", ", thanks." },
            { "got it", ", thanks." },
            { "got it,", " thanks." },
            { "thanks", " for the update." },
            { "thanks for", " the update." },
            { "thanks for the", " update." },
            { "thank you", " for the update." },
            { "sounds good", ", thanks." },
            { "understood", ", thanks." },
            { "let me check", " on that." },
            { "could you clarify", " what you need from me?" },
            { "sorry for the", " late reply." },
            { "sorry for the late", " reply." }
        };

        public static string Complete(string draft)
        {
            if (String.IsNullOrWhiteSpace(draft) || draft.Length > 100 || HasLineBreak(draft))
                return null;

            string suffix;
            string prefix = draft.TrimStart();
            if (DraftCompletions.TryGetValue(prefix, out suffix))
                return suffix;

            if (prefix.EndsWith(" ", StringComparison.Ordinal) &&
                DraftCompletions.TryGetValue(prefix.TrimEnd(' '), out suffix) &&
                suffix.StartsWith(" ", StringComparison.Ordinal))
                return suffix.Substring(1);

            return null;
        }

        public static string Reply(string incoming)
        {
            if (String.IsNullOrWhiteSpace(incoming) || incoming.Length > 1500)
                return null;

            string message = incoming.Trim();
            if (!HasSupportedText(message))
                return null;

            if (IsAny(message, "谢谢", "谢谢你", "感谢", "多谢", "辛苦了", "谢谢啦", "谢谢哈",
                "thanks", "thank you", "thank you so much", "many thanks", "much appreciated"))
                return IsEnglish(message) ? "You're welcome!" : "不客气！";

            if (IsAny(message, "在吗", "在不在", "在嘛"))
                return "在的，怎么啦？";

            if (IsAny(message, "你好", "您好", "嗨", "哈喽", "hi", "hey", "hello", "are you there"))
                return IsEnglish(message) ? "Hi, what's up?" : "你好，怎么啦？";

            if (IsAny(message, "好", "好的", "好嘞", "收到", "了解", "嗯嗯", "ok", "okay", "got it"))
                return null;

            return IsEnglish(message) ? ReplyInEnglish(message) : ReplyInChinese(message);
        }

        internal static string FollowUp(string outgoing)
        {
            return SpecificFollowUp(outgoing) ?? (IsEnglish(outgoing)
                ? "Let me know when you get a chance." : "你方便的时候，回我一下就好。");
        }

        internal static string SpecificFollowUp(string outgoing)
        {
            bool english = IsEnglish(outgoing);
            if (ContainsAny(outgoing, "字号", "字体", "菜单", "设置", "怎么调", "font", "settings", "menu"))
                return english ? "Which menu should I open first?" : "具体是从哪个菜单进去设置？";
            if (ContainsAny(outgoing, "会议", "时间", "几点", "有空", "meeting", "time works", "quick call"))
                return english ? "Let me know which time works for you." : "你方便的时候，帮我确认一下时间就好。";
            if (ContainsAny(outgoing, "几版", "哪一版", "哪一份", "哪个版本", "version", "which draft"))
                return english ? "Could you also confirm the version you're using?" : "也麻烦确认一下现在用的是哪一版。";
            return null;
        }

        internal static string ForShortIncoming(string incoming)
        {
            return IsEnglish(incoming) ? "Sounds good." : "好，有变化我们再同步。";
        }

        internal static string ForUnreadableChat(ChatCueDirection direction, IReadOnlyList<ChatMessage> conversation)
        {
            string context = conversation == null || conversation.Count == 0 ? null : conversation[conversation.Count - 1].Text;
            if (direction == ChatCueDirection.Outgoing && !string.IsNullOrWhiteSpace(context))
                return FollowUp(context);
            if (direction != ChatCueDirection.Unknown) return null;
            return "你好，方便聊两句吗？";
        }

        internal static string ReplyToMealInvitation(string incoming, IReadOnlyList<ChatMessage> conversation,
            IReadOnlyList<string> style)
        {
            if (string.IsNullOrWhiteSpace(incoming) ||
                !Regex.IsMatch(incoming, @"(?:我请你(?:去)?[吃喝]|这顿我请|我请客|请你吃个饭)") ||
                ContainsAny(incoming, "没法", "不能", "吃亏", "吃苦", "罚酒", "发票", "领导", "过一下材料"))
                return null;

            string opening = ContainsAny(incoming, "哈哈", "我发工资", "发工资了") || HasStyle(style, "哈哈")
                ? "哈哈好呀" : HasStyle(style, "好啊") ? "好啊" : "好呀";
            string place = null, lastProposal = null;
            bool waitsForPlace = false;
            // Only the final incoming turn can supply tentative options. An earlier chat can be on another topic.
            if (conversation != null)
            {
                for (int index = conversation.Count - 1; index >= 0 && index >= conversation.Count - 5; index--)
                {
                    ChatMessage turn = conversation[index];
                    if (turn.Direction != ChatCueDirection.Incoming) break;
                    if (turn.IsSupporting && turn.Text.StartsWith("[位置] ", StringComparison.Ordinal))
                    {
                        string title = turn.Text.Substring("[位置] ".Length).Trim();
                        Match branch = Regex.Match(title, @"[（(](?<branch>[\u3400-\u9fff]{2,12})(?:店|分店)?[）)…\.]*$");
                        if (place == null && branch.Success) place = branch.Groups["branch"].Value.TrimEnd('店');
                        else if (place == null && title.Length <= 18 && !ContainsAny(title, "…", "...")) place = title;
                    }
                    else if (!turn.IsSupporting)
                    {
                        Match nominal = Regex.Match(turn.Text, @"^(?:就)?(?<place>[\u3400-\u9fff]{2,10})(?:那个|那家)(?:吧|？|\?|。)?$");
                        if (nominal.Success && !ContainsAny(nominal.Groups["place"].Value, "你说", "我说", "之前", "上次", "不是", "不去", "想去"))
                            lastProposal = nominal.Groups["place"].Value;
                        waitsForPlace |= ContainsAny(turn.Text, "我看看", "再看看", "还没定", "看一下去哪", "哪家");
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(lastProposal) && (place == null || place.IndexOf(lastProposal, StringComparison.Ordinal) >= 0))
                place = lastProposal;
            bool mentionsDay = Regex.IsMatch(incoming, @"(?:周|星期|礼拜)[一二三四五六日天末]|今天|明天|后天|\d{1,2}[月日号]");
            bool mentionsHour = Regex.IsMatch(incoming, @"(?:\d{1,2}|[一二两三四五六七八九十]{1,2})点|\d{1,2}:\d{2}");
            if (mentionsDay && mentionsHour) return opening + "，我看看安排，晚点跟你确认。";
            if (mentionsDay) return opening + "，大概几点方便？";
            if (!string.IsNullOrWhiteSpace(place))
                return opening + "，那就" + place + "那家？你哪天方便？";
            return waitsForPlace ? opening + "，你看看哪家合适，我们再约时间？" :
                opening + "，你想去哪家？";
        }

        private static bool HasStyle(IReadOnlyList<string> style, string phrase)
        {
            if (style == null) return false;
            foreach (string sample in style)
                if (sample.IndexOf(phrase, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        internal static string ReplyToConfirmedReference(IReadOnlyList<ChatMessage> conversation)
        {
            if (conversation == null || conversation.Count < 2) return null;
            int latestIndex = conversation.Count - 1;
            while (latestIndex >= 0 && conversation[latestIndex].IsSupporting) latestIndex--;
            if (latestIndex < 1) return null;
            ChatMessage latest = conversation[latestIndex];
            if (latest.Direction != ChatCueDirection.Incoming || string.IsNullOrWhiteSpace(latest.Text)) return null;
            string request = latest.Text;
            bool version = ContainsAny(request, "发", "传", "哪份", "哪个版本", "用哪版");
            bool reference = ContainsAny(request, "刚才", "刚说", "那份", "那一份", "哪个", "哪份", "那个", "这个");
            bool schedule = ContainsAny(request, "那会儿", "这个时间", "那个时间", "就定", "定你说", "按你说的时间");
            if (!(version && reference) && !schedule) return null;

            for (int index = latestIndex - 1; index >= 0; index--)
            {
                ChatMessage turn = conversation[index];
                if (turn.IsSupporting || turn.Direction != ChatCueDirection.Outgoing || string.IsNullOrWhiteSpace(turn.Text)) continue;
                string own = turn.Text;
                if (ContainsAny(own, "可能", "暂定", "待定", "再确认", "看情况", "先等等", "我改", "换成", "改成"))
                {
                    if (schedule && ContainsAny(own, "时间", "有空", "可以", "安排", "几点", "点"))
                        return "我先确认一下时间，确定了再跟你说。";
                    if (version && reference) return null;
                    continue;
                }
                if (schedule)
                {
                    Match match = Regex.Match(own,
                        @"(?<slot>(?:(?:(?:周|星期)[一二三四五六日天]|[今明后]天)\s*)?(?:早上|上午|中午|下午|晚上)?\s*(?:[0-9一二三四五六七八九十两]{1,3}点(?:半|[0-9一二三四五六七八九十]{1,3}分)?|\d{1,2}[:：]\d{2}))\s*(?:我)?(?:都)?(?:可以|方便|有空|没问题)");
                    if (match.Success) return "可以，就定" + match.Groups["slot"].Value.Trim() + "。";
                }
                if (version && reference)
                {
                    Match match = Regex.Match(own,
                        @"(?:^|[，,。！!])\s*(?:(?:请|麻烦你)?\s*(?:先|就)?\s*(?:发给我|发我|发|给我|用))\s*(?<file>[^，,。！？!?；;：:\n]{1,22}(?:版|稿|PDF|Word|Excel|PPT))(?=\s*(?:[，,。！？!?；;]|$|就好))",
                        RegexOptions.IgnoreCase);
                    if (match.Success && !ContainsAny(match.Groups["file"].Value, "还是", "都可以", "之后再", "或者"))
                        return "对，先发" + match.Groups["file"].Value.Trim() + "就好。";
                }
                // Once the user has covered this detail, do not resurrect an older preference.
                if ((schedule && ContainsAny(own, "时间", "哪天", "没空", "点")) ||
                    (version && ContainsAny(own, "版本", "修订版", "初版", "那份", "先发")))
                    return null;
            }
            return null;
        }

        internal static bool UsesKnownReferences(string reply, IReadOnlyList<ChatMessage> conversation)
        {
            if (string.IsNullOrWhiteSpace(reply) || conversation == null) return false;
            const string pattern = @"(?i)(?<![A-Za-z0-9])v\d+(?:[._-]\d+)*|\d{1,2}月\d{1,2}[日号]|(?:(?:周|星期)[一二三四五六日天]|Monday|Tuesday|Wednesday|Thursday|Friday|Saturday|Sunday)";
            foreach (Match mention in Regex.Matches(reply, pattern))
            {
                bool stated = false;
                string reference = NormalizeReference(mention.Value);
                foreach (ChatMessage turn in conversation)
                {
                    if (string.IsNullOrWhiteSpace(turn.Text)) continue;
                    foreach (Match source in Regex.Matches(turn.Text, pattern))
                        if (string.Equals(reference, NormalizeReference(source.Value), StringComparison.OrdinalIgnoreCase))
                        {
                            stated = true;
                            break;
                        }
                    if (stated) break;
                }
                if (!stated) return false;
            }
            return true;
        }

        private static string NormalizeReference(string value)
        {
            return value.Replace("星期", "周").Replace("周天", "周日").Replace("号", "日");
        }

        private static string ReplyInChinese(string message)
        {
            bool asksQuestion = ContainsAny(message, "？", "?", "吗", "能不能", "可不可以", "请问", "能否");
            if (ContainsAny(message, "什么进度", "进展怎么样", "进度怎么样", "进展如何", "进度如何"))
                return "你想先了解哪一部分的进展？";

            if (asksQuestion && ContainsAny(message, "开会", "会议", "电话", "聊一下", "碰一下", "有空"))
                return "方便说一下大概需要多久吗？";

            if (ContainsAny(message, "发我", "发给我") && ContainsAny(message, "材料", "文件", "附件", "文档", "版本", "报告"))
                return "你需要哪个版本？";

            if (asksQuestion && ContainsAny(message, "材料", "文件", "附件", "文档", "版本", "报告"))
                return "方便说一下主要需要确认哪一部分吗？";

            if (asksQuestion && ContainsAny(message, "发我", "发给我", "帮忙", "帮我", "麻烦"))
                return "方便说一下具体需要什么吗？";

            if (asksQuestion)
                return "你比较关心哪一点？";

            return "收到，谢谢。";
        }

        private static string ReplyInEnglish(string message)
        {
            bool asksQuestion = ContainsAny(message, "?", "can you ", "could you ", "would you ", "do you ");
            if (ContainsAny(message, "any update", "any progress", "status update", "how is it going with"))
                return "Which part would you like an update on?";

            if (asksQuestion && ContainsAny(message, "meet", "quick call", "available", "free to chat"))
                return "How much time should we set aside?";

            if (ContainsAny(message, "send me", "send over", "share the") && ContainsAny(message, "document", "attachment", "version", "report", "deck"))
                return "Which version do you need?";

            if (asksQuestion && ContainsAny(message, "document", "attachment", "version", "report", "deck"))
                return "Which part would you like me to look at?";

            if (asksQuestion && ContainsAny(message, "send me", "share", "need", "help"))
                return "Could you clarify what you need from me?";

            if (asksQuestion)
                return "Could you say a little more about what you have in mind?";

            return "Got it, thanks.";
        }

        private static bool HasLineBreak(string value)
        {
            return value.IndexOf('\r') >= 0 || value.IndexOf('\n') >= 0 ||
                value.IndexOf('\u2028') >= 0 || value.IndexOf('\u2029') >= 0;
        }

        private static bool IsAny(string message, params string[] alternatives)
        {
            string simplified = message.TrimEnd('。', '.', '！', '!', '？', '?', '~', '～', ' ');
            foreach (string alternative in alternatives)
            {
                if (String.Equals(simplified, alternative, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static bool ContainsAny(string message, params string[] alternatives)
        {
            foreach (string alternative in alternatives)
            {
                if (message.IndexOf(alternative, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        private static bool IsEnglish(string message)
        {
            foreach (char character in message)
            {
                if (IsChinese(character))
                    return false;
            }
            return true;
        }

        private static bool HasSupportedText(string message)
        {
            foreach (char character in message)
            {
                if (IsChinese(character) || (character >= 'A' && character <= 'Z') ||
                    (character >= 'a' && character <= 'z'))
                    return true;
            }
            return false;
        }

        private static bool IsChinese(char character)
        {
            return character >= '\u3400' && character <= '\u9FFF';
        }
    }
}
