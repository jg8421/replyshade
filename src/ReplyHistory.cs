using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace WechatAi
{
    internal sealed class ReplyHistory
    {
        private enum Scene { Unknown, Meal, Schedule, WorkRequest, Thanks, Apology, Congratulations }
        private enum Language { Unknown, Chinese, English }
        private enum Register { Neutral, Casual, Professional }
        private const byte FormatVersion = 2;
        private const int MaxExamples = 320;
        private const int MaxImportBytes = 1024 * 1024;
        private const int MaxStoreBytes = 64 * 1024;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private static readonly byte[] StoreEntropy = Encoding.UTF8.GetBytes("JerryGong.WechatAi.ReplyStyle.2");
        private static readonly Regex Space = new Regex(@"[\s\p{Cc}\p{Cf}]+", RegexOptions.CultureInvariant);
        private static readonly Regex Word = new Regex(@"[\p{L}\p{N}]", RegexOptions.CultureInvariant);
        private static readonly Regex Emoji = new Regex("😂|😄|🤣|🥹|🙌|🙏|👍|😊|🥰|😅|😆|😉|😁|🤝");
        private static readonly Regex ShortContinuation = new Regex(
            @"^(?:(?:你|您)?(?:看看|看一下|看下|帮我看看|考虑下|确认下|决定吧)|你定吧)[哈呀呢吧。！!？?～~\s]*$");
        private static readonly Regex Han = new Regex(@"\p{IsCJKUnifiedIdeographs}");
        private static readonly Regex EnglishWord = new Regex(@"(?<![a-z])[a-z]{2,}(?![a-z])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Professional = new Regex(
            @"会议|会前|会后|汇报|材料|附件|客户|项目|报表|文档|合同|评审|同事|请问您|(?:麻烦|请问|烦请).{0,8}(?:确认|反馈|查收)|\b(?:meeting|presentation|deliverable|client|attachment|proposal|review|report|staff)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Casual = new Regex(
            @"哈哈|嘻嘻|嘿嘿|宝贝|晚饭|聚餐|逛(?:街|一逛)|干饭|周末一起|😂|🤣|🥰|\b(?:lol|lmao|hang\s+out)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly KeyValuePair<Scene, Regex>[] ScenePatterns =
        {
            ScenePattern(Scene.Meal, @"请.{0,8}(?:吃|喝)|(?:一起|要不要|想不想|约.{0,4}).{0,10}(?:吃(?:饭|个|顿)|喝.{0,4}(?:咖啡|茶|酒)|聚餐|饭局)|吃.{0,3}(?:顿饭|午饭|晚饭)|\b(?:grab|go\s+(?:for|out\s+for)|treat\s+you\s+to)\s+(?:coffee|lunch|dinner)\b"),
            ScenePattern(Scene.Schedule, @"(?:哪天|几点|什么时候|改到|改个时间|推迟|提前到|改期|约个时间|有空|方便.{0,4}开会|(?:明|今|后)天.{0,6}(?:见|开会))|\b(?:reschedule|what\s+time|what\s+day|are\s+you\s+free|is\s+\w+\s+available)\b"),
            ScenePattern(Scene.WorkRequest, @"(?:帮忙|麻烦|帮我|能否|能不能|请)\s*[^。！？!?]{0,14}(?:看下|看一下|确认|复核|修改|发一下|转发|过一遍|更新|准备|补一下)|(?:发你|附件|发给你).{0,18}(?:看看|请查收|你过一下|帮忙)|\b(?:can|could|would)\s+you\s+(?:please\s+)?(?:review|send|confirm|check|prepare|update|revise)\b"),
            ScenePattern(Scene.Apology, @"对不起|不好意思|抱歉|真不好意思|\b(?:sorry|my\s+apologies|apologize)\b"),
            ScenePattern(Scene.Congratulations, @"恭喜|祝贺|新年快乐|生日快乐|节日快乐|\b(?:congratulations|congrats|happy\s+birthday|happy\s+new\s+year)\b"),
            ScenePattern(Scene.Thanks, @"^(?:真的|太|非常|多|特别)?(?:谢谢|感谢|辛苦你了|辛苦啦)|\b(?:thank\s+you|many\s+thanks|much\s+appreciated|thanks\s+(?:a\s+lot|for|so\s+much))\b")
        };

        // A closed vocabulary keeps old names, venues and commitments out of new suggestions.
        private static readonly string[] Openers =
        {
            "", "哈哈哈哈", "哈哈哈", "哈哈", "好嘞", "好呀", "好啊", "好滴", "行呀", "行啊", "可以呀", "可以啊",
            "没问题", "没事儿", "没事", "没关系", "不客气", "收到", "好的", "谢谢", "辛苦啦", "嗯嗯", "对呀",
            "Sounds good", "No worries", "Got it", "Thanks", "Thank you", "Sure"
        };

        private sealed class Style
        {
            internal Scene Scene;
            internal Language Language;
            internal Register Register;
            internal byte Opener;
            internal byte Length;
            internal byte Punctuation;
            internal bool HasEmoji;
            internal byte[] Fingerprint;

            internal int Signature
            {
                get { return Opener | Length << 8 | Punctuation << 10 | (HasEmoji ? 1 << 12 : 0); }
            }

            internal string Describe()
            {
                var signals = new List<string>();
                if (Opener != 0) signals.Add("常用开头「" + Openers[Opener] + "」");
                signals.Add(Length == 0 ? "偏一句简短口语" : Length == 1 ? "偏简短直接" : "习惯补一句细节");
                if (Punctuation == 1) signals.Add("有时用问句接话");
                if (Punctuation == 2) signals.Add("有时用感叹号表达语气");
                if (HasEmoji) signals.Add("语境合适时会加一个表情");
                return string.Join("，", signals);
            }
        }

        private readonly string path;
        private readonly object gate = new object();
        private List<Style> examples;

        internal ReplyHistory() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Jerry Gong", "WeChatInlineAi", "reply-style.bin")) { }

        internal ReplyHistory(string path)
        {
            this.path = Path.GetFullPath(path);
        }

        internal int Count
        {
            get { lock (gate) return Read().Count; }
        }

        internal void Clear()
        {
            lock (gate)
            {
                try { File.Delete(path); }
                catch (DirectoryNotFoundException) { }
                examples = new List<Style>();
            }
        }

        internal int LearnVisible(ChatCue cue)
        {
            if (cue == null || !cue.HasView) return 0;
            var incoming = new List<string>(3);
            var learned = new List<Style>();
            foreach (ChatMessage message in cue.Messages)
            {
                if (message.IsSupporting) continue;
                if (message.Direction == ChatCueDirection.Incoming)
                {
                    incoming.Add(message.Text);
                    if (incoming.Count > 3) incoming.RemoveAt(0);
                    continue;
                }

                if (message.Direction == ChatCueDirection.Outgoing && incoming.Count > 0)
                {
                    string anchor = incoming[incoming.Count - 1];
                    Scene scene = Classify(anchor);
                    if (scene == Scene.Unknown && incoming.Count > 1 && !string.IsNullOrWhiteSpace(anchor) &&
                        ShortContinuation.IsMatch(anchor.Trim())) scene = Classify(incoming[incoming.Count - 2]);
                    if (scene != Scene.Unknown)
                    {
                        string context = string.Join("\n", incoming);
                        Style style = Extract(anchor, message.Text, scene, context);
                        if (style != null) learned.Add(style);
                    }
                }
                incoming.Clear();
            }
            return Append(learned);
        }

        internal int ImportTsv(string filePath)
        {
            var learned = new List<Style>();
            using (var stream = File.OpenRead(filePath))
            {
                if (stream.Length > MaxImportBytes) throw new InvalidDataException("历史样例文件不能超过 1 MB。");
                using (var reader = new StreamReader(stream, Utf8, false))
                {
                    string line;
                    int lineNumber = 0;
                    while ((line = reader.ReadLine()) != null)
                    {
                        lineNumber++;
                        if (lineNumber == 1) line = line.TrimStart('\uFEFF');
                        if (string.IsNullOrWhiteSpace(line)) continue;
                        string[] fields = line.Split('\t');
                        if (fields.Length == 2 && lineNumber == 1 && IsHeader(fields)) continue;
                        if (fields.Length != 2 || fields.Any(string.IsNullOrWhiteSpace) || line.IndexOf('\0') >= 0)
                            throw new InvalidDataException("第 " + lineNumber + " 行需要两列，依次为收到的消息和你当时的回复。");
                        Style style = Extract(fields[0], fields[1], Scene.Unknown);
                        if (style != null) learned.Add(style);
                    }
                }
            }
            return Append(learned);
        }

        internal string[] FindStyleExamples(string incoming)
        {
            Scene scene = Classify(incoming);
            if (scene == Scene.Unknown) return new string[0];
            Language language = DetectLanguage(incoming);
            if (language == Language.Unknown) return new string[0];
            Register register = DetectRegister(incoming, scene);
            try
            {
                lock (gate)
                {
                    return Read().Where(style => style.Scene == scene && style.Language == language &&
                                                 style.Register == register)
                        .Reverse().GroupBy(style => style.Signature)
                        .OrderByDescending(group => group.Count()).Take(2)
                        .Select(group => group.First().Describe()).ToArray();
                }
            }
            catch (InvalidDataException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (CryptographicException) { }
            return new string[0];
        }

        private static KeyValuePair<Scene, Regex> ScenePattern(Scene scene, string pattern)
        {
            return new KeyValuePair<Scene, Regex>(scene, new Regex(pattern,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
        }

        private static Scene Classify(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > 750) return Scene.Unknown;
            text = Space.Replace(text, " ").Trim();
            foreach (var pattern in ScenePatterns)
                if (pattern.Value.IsMatch(text)) return pattern.Key;
            return Scene.Unknown;
        }

        private static Language DetectLanguage(string text)
        {
            int han = Han.Matches(text).Count;
            int english = EnglishWord.Matches(text).Count;
            if (han >= 2 && (english <= 2 || han > english)) return Language.Chinese;
            if (english != 0 && han == 0) return Language.English;
            return Language.Unknown;
        }

        private static Register DetectRegister(string text, Scene scene)
        {
            if (scene == Scene.WorkRequest || Professional.IsMatch(text)) return Register.Professional;
            if (scene == Scene.Meal || Casual.IsMatch(text)) return Register.Casual;
            return Register.Neutral;
        }

        private static Style Extract(string incoming, string reply, Scene anchorScene, string context = null)
        {
            if (string.IsNullOrWhiteSpace(incoming) || string.IsNullOrWhiteSpace(reply)) return null;
            incoming = Space.Replace(incoming, " ").Trim();
            reply = Space.Replace(reply, " ").Trim();
            if (incoming.Length < 2 || incoming.Length > 750 || reply.Length < 2 || reply.Length > 240 ||
                !Word.IsMatch(reply)) return null;
            Scene scene = anchorScene == Scene.Unknown ? Classify(incoming) : anchorScene;
            if (scene == Scene.Unknown) return null;
            Language language = DetectLanguage(reply);
            if (language == Language.Unknown || language != DetectLanguage(incoming)) return null;
            Register register = DetectRegister(context ?? incoming, scene);
            if (register == Register.Neutral) register = DetectRegister(reply, scene);

            byte opener = 0;
            for (byte i = 1; i < Openers.Length; i++)
            {
                string candidate = Openers[i];
                if (!reply.StartsWith(candidate, StringComparison.OrdinalIgnoreCase)) continue;
                bool english = candidate[0] <= 127;
                if (english && reply.Length > candidate.Length && char.IsLetterOrDigit(reply[candidate.Length])) continue;
                opener = i;
                break;
            }

            char tail = reply[reply.Length - 1];
            byte punctuation = (byte)(tail == '？' || tail == '?' ? 1 : tail == '！' || tail == '!' ? 2 : 0);
            byte[] fingerprint;
            using (var hash = SHA256.Create())
                fingerprint = hash.ComputeHash(Utf8.GetBytes(incoming + "\n" + reply));
            return new Style
            {
                Scene = scene,
                Language = language,
                Register = register,
                Opener = opener,
                Length = (byte)(reply.Length <= 16 ? 0 : reply.Length <= 38 ? 1 : 2),
                Punctuation = punctuation,
                HasEmoji = Emoji.IsMatch(reply),
                Fingerprint = fingerprint
            };
        }

        private static bool IsHeader(string[] fields)
        {
            string first = fields[0].Trim();
            string second = fields[1].Trim();
            return (string.Equals(first, "incoming", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(second, "reply", StringComparison.OrdinalIgnoreCase)) ||
                (first == "收到的消息" && (second == "我的回复" || second == "你的回复"));
        }

        private int Append(List<Style> learned)
        {
            if (learned.Count == 0) return 0;
            lock (gate)
            {
                var updated = new List<Style>(Read());
                var known = new HashSet<string>(updated.Select(style => Convert.ToBase64String(style.Fingerprint)),
                    StringComparer.Ordinal);
                var newExamples = learned.Where(style => known.Add(Convert.ToBase64String(style.Fingerprint))).ToList();
                if (newExamples.Count == 0) return 0;
                updated.AddRange(newExamples);
                if (updated.Count > MaxExamples) updated.RemoveRange(0, updated.Count - MaxExamples);
                Save(updated);
                examples = updated;
                return Math.Min(newExamples.Count, MaxExamples);
            }
        }

        private List<Style> Read()
        {
            if (examples != null) return examples;
            if (!File.Exists(path)) return examples = new List<Style>();

            byte[] encrypted;
            using (var stream = File.OpenRead(path))
            {
                if (stream.Length <= 0 || stream.Length > MaxStoreBytes)
                    throw new InvalidDataException("本机回复风格记录无法读取。");
                encrypted = new byte[(int)stream.Length];
                int loaded = 0;
                while (loaded < encrypted.Length)
                {
                    int count = stream.Read(encrypted, loaded, encrypted.Length - loaded);
                    if (count == 0) throw new EndOfStreamException();
                    loaded += count;
                }
            }

            byte[] plain = ProtectedData.Unprotect(encrypted, StoreEntropy, DataProtectionScope.CurrentUser);
            try
            {
                using (var stream = new MemoryStream(plain))
                using (var reader = new BinaryReader(stream))
                {
                    if (reader.ReadByte() != FormatVersion) throw new InvalidDataException("本机回复风格记录版本无法读取。");
                    int count = reader.ReadUInt16();
                    if (count > MaxExamples) throw new InvalidDataException("本机回复风格记录无法读取。");
                    var loaded = new List<Style>(count);
                    for (int i = 0; i < count; i++)
                    {
                        var style = new Style
                        {
                            Scene = (Scene)reader.ReadByte(),
                            Language = (Language)reader.ReadByte(),
                            Register = (Register)reader.ReadByte(),
                            Opener = reader.ReadByte(),
                            Length = reader.ReadByte(),
                            Punctuation = reader.ReadByte(),
                            HasEmoji = reader.ReadBoolean(),
                            Fingerprint = reader.ReadBytes(32)
                        };
                        if (style.Scene < Scene.Meal || style.Scene > Scene.Congratulations ||
                            style.Language < Language.Chinese || style.Language > Language.English ||
                            style.Register < Register.Neutral || style.Register > Register.Professional ||
                            style.Opener >= Openers.Length || style.Length > 2 || style.Punctuation > 2 ||
                            style.Fingerprint.Length != 32) throw new InvalidDataException("本机回复风格记录无法读取。");
                        loaded.Add(style);
                    }
                    if (stream.Position != stream.Length) throw new InvalidDataException("本机回复风格记录无法读取。");
                    return examples = loaded;
                }
            }
            finally { Array.Clear(plain, 0, plain.Length); }
        }

        private void Save(List<Style> updated)
        {
            byte[] plain;
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(FormatVersion);
                writer.Write((ushort)updated.Count);
                foreach (Style style in updated)
                {
                    writer.Write((byte)style.Scene);
                    writer.Write((byte)style.Language);
                    writer.Write((byte)style.Register);
                    writer.Write(style.Opener);
                    writer.Write(style.Length);
                    writer.Write(style.Punctuation);
                    writer.Write(style.HasEmoji);
                    writer.Write(style.Fingerprint);
                }
                writer.Flush();
                plain = stream.ToArray();
            }

            byte[] encrypted;
            try { encrypted = ProtectedData.Protect(plain, StoreEntropy, DataProtectionScope.CurrentUser); }
            finally { Array.Clear(plain, 0, plain.Length); }
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(encrypted, 0, encrypted.Length);
                    stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temporaryPath, path, null);
                else File.Move(temporaryPath, path);
            }
            finally { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); }
        }
    }
}
