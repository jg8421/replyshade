using System;
using System.Drawing;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace WechatAi
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Native.SetProcessDpiAwarenessContext(new IntPtr(-4));
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool first;
            using (var single = new Mutex(false, "Local\\JerryGong.WechatAi", out first))
            {
                if (!first) return;
                using (var app = new Assistant()) Application.Run(app);
            }
        }
    }

    internal sealed class Assistant : ApplicationContext
    {
        private enum Trigger { OpenChat, ContinueDraft, CopiedMessage }

        private sealed class Offer
        {
            internal IntPtr Window, Focus;
            internal Rectangle WindowBounds, Editor;
            internal int Version, MessageSignature;
            internal ChatCueDirection Direction;
            internal Point TextPosition;
            internal string Text, SourceAnchor;
            internal bool EmptyDraft;
        }

        private readonly Control ui = new Control();
        private readonly GhostOverlay preview = new GhostOverlay();
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 65 };
        private readonly NotifyIcon tray;
        private readonly ToolStripMenuItem pause;
        private readonly InputWatch input;
        private readonly LocalModel model;
        private readonly ReplyHistory history;
        private readonly Func<IntPtr, bool> matchesWindow;
        private Offer offer;
        private CancellationTokenSource generation;
        private IntPtr target, lastForeground;
        private Rectangle lastBounds, lastEditor;
        private DateTime due = DateTime.MaxValue;
        private DateTime nextProbe;
        private Trigger next;
        private string copiedMessage;
        private int retries, lastViewport;
        private bool paused, warmRequested;

        internal Assistant(Func<IntPtr, bool> matchesWindow = null, bool useModel = true, ReplyHistory history = null)
        {
            this.matchesWindow = matchesWindow ?? Native.WeChat;
            this.history = history ?? new ReplyHistory();
            model = useModel ? new LocalModel() : null;
            var uiHandle = ui.Handle;
            pause = new ToolStripMenuItem("暂停", null, delegate { SetPaused(!paused); });
            var menu = new ContextMenuStrip();
            menu.Items.Add(pause);
            menu.Items.Add("导入回复语气样例…", null, delegate { ImportStyle(); });
            menu.Items.Add("清除本机语气样例…", null, delegate { ClearStyle(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出", null, delegate { ExitThread(); });
            tray = new NotifyIcon { Icon = SystemIcons.Information, Text = "微信 AI 悬浮回复", ContextMenuStrip = menu, Visible = true };
            input = new InputWatch(Dispatch, delegate { return Volatile.Read(ref target); }, CanAccept, OnKey, OnMouse, Accept);
            timer.Tick += Tick;
            timer.Start();
        }

        private void Dispatch(Action action)
        {
            if (ui.IsDisposed) return;
            try { ui.BeginInvoke(action); }
            catch (InvalidOperationException) { }
        }

        private void SetPaused(bool value)
        {
            paused = value;
            pause.Text = value ? "继续" : "暂停";
            Volatile.Write(ref target, IntPtr.Zero);
            input.SetActive(false);
            lastForeground = IntPtr.Zero;
            Invalidate();
        }

        private void Tick(object sender, EventArgs e)
        {
            if (paused) return;
            IntPtr foreground = Native.GetForegroundWindow();
            if (foreground != lastForeground)
            {
                Invalidate();
                lastForeground = foreground;
                lastEditor = Rectangle.Empty;
                lastViewport = 0;
                IntPtr selected = matchesWindow(foreground) ? foreground : IntPtr.Zero;
                Volatile.Write(ref target, selected);
                input.SetActive(selected != IntPtr.Zero);
                lastBounds = Native.Bounds(selected);
                if (selected != IntPtr.Zero)
                    Schedule(Trigger.OpenChat, 105);
            }

            IntPtr window = Volatile.Read(ref target);
            if (window == IntPtr.Zero) return;
            Rectangle bounds = Native.Bounds(window);
            if (bounds != lastBounds)
            {
                lastBounds = bounds;
                lastEditor = Rectangle.Empty;
                lastViewport = 0;
                Schedule(Trigger.OpenChat, 130);
            }
            Offer active = Volatile.Read(ref offer);
            if (active != null && !CanAccept(window)) Hide();
            DateTime now = DateTime.UtcNow;
            if (due > now)
            {
                if (due == DateTime.MaxValue && generation == null && now >= nextProbe &&
                    !lastEditor.IsEmpty && (active == null || active.EmptyDraft))
                    ProbeRecentChat(window, now);
                return;
            }

            var trigger = next;
            var message = copiedMessage;
            due = DateTime.MaxValue;
            copiedMessage = null;
            Generate(window, trigger, message);
        }

        private void ProbeRecentChat(IntPtr window, DateTime now)
        {
            nextProbe = now.AddMilliseconds(660);
            int viewport = ChatContext.RecentViewportStamp(window, lastEditor);
            if (viewport == 0) return;
            bool changed = lastViewport != 0 && lastViewport != viewport;
            lastViewport = viewport;
            if (changed) Schedule(Trigger.OpenChat, 35);
        }

        private void OnMouse(Point point, bool leftClick, IntPtr clicked)
        {
            IntPtr window = Volatile.Read(ref target);
            if (paused || window == IntPtr.Zero || Native.GetForegroundWindow() != window) return;
            Invalidate();
            nextProbe = DateTime.UtcNow.AddMilliseconds(850);
            if (!leftClick || Native.GetAncestor(clicked, 2) != window || !lastBounds.Contains(point)) return;
            if (IsSidebarClick(window, lastBounds, lastEditor, point) ||
                (!lastEditor.IsEmpty && (ComposerTextArea(window, lastEditor).Contains(point) ||
                    (point.X >= lastEditor.Left && point.X < lastEditor.Right &&
                    point.Y >= lastBounds.Top + Scale(window, 75) && point.Y < lastEditor.Top))))
                Schedule(Trigger.OpenChat, 105);
        }

        private static bool IsSidebarClick(IntPtr window, Rectangle bounds, Rectangle editor, Point point)
        {
            int navEnd = editor.IsEmpty ? bounds.Left + bounds.Width / 2 : editor.Left;
            return point.X >= bounds.Left + Scale(window, 45) && point.X < navEnd - Scale(window, 4) &&
                point.Y >= bounds.Top + Scale(window, 63) && point.Y < bounds.Bottom - Scale(window, 15);
        }

        private void OnKey(int key, bool command, bool control, bool alt)
        {
            IntPtr window = Volatile.Read(ref target);
            if (paused || window == IntPtr.Zero || Native.GetForegroundWindow() != window) return;
            Invalidate();
            nextProbe = DateTime.UtcNow.AddMilliseconds(850);
            if (command)
            {
                if (key == 'L')
                {
                    LearnVisible(window);
                    return;
                }
                try
                {
                    string message = Clipboard.ContainsText() ? Clipboard.GetText() : null;
                    if (!string.IsNullOrWhiteSpace(message) && message.Length <= 420)
                    {
                        Schedule(Trigger.CopiedMessage, 60);
                        copiedMessage = message;
                    }
                }
                catch (System.Runtime.InteropServices.ExternalException) { }
            }
            else if ((control && key == 9) || (alt && (key == 0x26 || key == 0x28)))
            {
                Schedule(Trigger.OpenChat, 125);
            }
            else if (!alt && key != 13 && IsDraftKey(key) && (!control || key == 'V'))
            {
                Schedule(Trigger.ContinueDraft, 330);
            }
        }

        private void ImportStyle()
        {
            using (var choice = new OpenFileDialog
            {
                Title = "选择本机 UTF-8 回复样例",
                Filter = "聊天回复对 (*.tsv)|*.tsv|所有文件 (*.*)|*.*",
                CheckFileExists = true
            })
            {
                if (choice.ShowDialog() == DialogResult.OK)
                    UpdateStyle(delegate { return history.ImportTsv(choice.FileName); });
            }
        }

        private void ClearStyle()
        {
            if (MessageBox.Show("移除当前 Windows 用户已保存的回复语气样例？", "微信 AI 悬浮回复",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            try
            {
                history.Clear();
                StyleNotice("已清除本机语气样例。");
            }
            catch (IOException) { StyleNotice("无法清除语气样例。"); }
            catch (UnauthorizedAccessException) { StyleNotice("无法清除语气样例。"); }
        }

        private async void LearnVisible(IntPtr window)
        {
            var bounds = Native.Bounds(window);
            var editor = ComposerLayout.Find(window);
            int version = input.Version;
            if (editor.IsEmpty) { StyleNotice("请在电脑版微信打开有往来消息的聊天。"); return; }
            var source = new CancellationTokenSource();
            generation = source;
            try
            {
                ChatCue cue = await ChatContext.ReadAsync(window, editor, source.Token);
                if (source.IsCancellationRequested || !StillCurrent(window, IntPtr.Zero, bounds, version, true)) return;
                if (!cue.HasView) { StyleNotice("当前可见对话读取失败。"); return; }
                UpdateStyle(delegate { return history.LearnVisible(cue); });
            }
            catch (OperationCanceledException) { }
            catch (System.Runtime.InteropServices.ExternalException) { StyleNotice("当前可见对话读取失败。"); }
            finally
            {
                if (generation == source) generation = null;
                source.Dispose();
            }
            if (StillCurrent(window, IntPtr.Zero, bounds, version, true)) Schedule(Trigger.OpenChat, 85);
        }

        private void UpdateStyle(Func<int> add)
        {
            try
            {
                int count = add();
                StyleNotice(count > 0 ? "本机新增 " + count + " 条语气样例。" : "没有新增可用的语气样例。");
            }
            catch (InvalidDataException) { StyleNotice("请检查样例格式或本机语气库。"); }
            catch (IOException) { StyleNotice("无法读取或保存语气样例。"); }
            catch (UnauthorizedAccessException) { StyleNotice("无法访问语气样例文件。"); }
            catch (CryptographicException) { StyleNotice("无法打开本机已加密的语气库。"); }
            catch (ArgumentException) { StyleNotice("样例文件格式有误。"); }
        }

        private void StyleNotice(string text)
        {
            tray.ShowBalloonTip(2500, "微信 AI 悬浮回复", text, ToolTipIcon.Info);
        }

        private static bool IsDraftKey(int key)
        {
            return key == 8 || key == 32 || key == 46 || key == 0xE5 || key == 0xE7 ||
                (key >= '0' && key <= 'Z') || (key >= 0x60 && key <= 0x6F) || (key >= 0xBA && key <= 0xE2);
        }

        private void Schedule(Trigger trigger, int delay)
        {
            Invalidate();
            next = trigger;
            retries = trigger == Trigger.OpenChat ? 2 : 0;
            due = DateTime.UtcNow.AddMilliseconds(delay);
        }

        private void RetryOpenChat(IntPtr window, Trigger trigger, int version)
        {
            if (trigger != Trigger.OpenChat || retries == 0 || input.Version != version ||
                Native.GetForegroundWindow() != window) return;
            retries--;
            due = DateTime.UtcNow.AddMilliseconds(190);
        }

        private static Rectangle ComposerTextArea(IntPtr window, Rectangle editor)
        {
            return Rectangle.FromLTRB(editor.Left + Scale(window, 4), editor.Top + Scale(window, 4),
                editor.Right - Scale(window, 6), editor.Bottom - Scale(window, 38));
        }

        private async void Generate(IntPtr window, Trigger trigger, string incoming)
        {
            if (paused || Native.IsIconic(window) || Native.GetForegroundWindow() != window) return;
            Rectangle bounds = Native.Bounds(window);
            IntPtr focus = Native.Focus(window);
            int version = input.Version;
            if (focus == IntPtr.Zero || bounds.IsEmpty)
            {
                RetryOpenChat(window, trigger, version);
                return;
            }
            Rectangle editor = trigger == Trigger.ContinueDraft && !lastEditor.IsEmpty && bounds.Contains(lastEditor)
                ? lastEditor : ComposerLayout.Find(window);
            lastEditor = editor;
            if (editor.IsEmpty || !Native.PointInWindow(window, FirstLine(window, editor)))
            {
                RetryOpenChat(window, trigger, version);
                return;
            }
            if (!input.Available)
            {
                RetryOpenChat(window, trigger, version);
                return;
            }
            if (trigger == Trigger.OpenChat)
            {
                int currentViewport = ChatContext.RecentViewportStamp(window, editor);
                if (currentViewport != 0) lastViewport = currentViewport;
                nextProbe = DateTime.UtcNow.AddMilliseconds(660);
            }

            var source = new CancellationTokenSource();
            generation = source;
            try
            {
                var token = source.Token;
                bool blank;
                ComposerReading draft = null;
                Point point = FirstLine(window, editor);
                using (EditorFrame frame = EditorFrame.Capture(window, editor))
                {
                    if (frame == null)
                    {
                        RetryOpenChat(window, trigger, version);
                        return;
                    }
                    blank = frame.IsBlank(window);
                    if (!blank && trigger == Trigger.ContinueDraft)
                    {
                        var first = new Rectangle(0, 0, Math.Min(frame.Image.Width, Scale(window, 680)),
                            Math.Min(frame.Image.Height, Scale(window, 28)));
                        using (var image = frame.Image.Clone(first, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                            draft = await ComposerOcr.InspectAsync(image, token);
                        if (draft != null)
                            point = new Point(frame.Region.Left + draft.Bounds.Right + Scale(window, 2),
                                frame.Region.Top + draft.Bounds.Top + draft.Bounds.Height / 2);
                    }
                }

                string suggestion;
                string sourceAnchor = null;
                int messageSignature = 0;
                ChatCueDirection direction = ChatCueDirection.Unknown;
                if (trigger == Trigger.ContinueDraft)
                {
                    if (blank || draft == null || string.IsNullOrWhiteSpace(draft.Text) || draft.Text.Length > 75 ||
                        draft.Text.IndexOfAny(new[] { '\n', '\r' }) >= 0 ||
                        draft.Bounds.Left > Scale(window, 16) || point.X > editor.Right - Scale(window, 80) ||
                        !StillCurrent(window, focus, bounds, version)) return;
                    string text = draft.Text.TrimStart();
                    if ("。！？!?".IndexOf(text[text.Length - 1]) >= 0) return;
                    suggestion = SuggestionEngine.Complete(text);
                    if (suggestion == null && text.Length >= 5 && model != null && model.Available)
                    {
                        using (var budget = CancellationTokenSource.CreateLinkedTokenSource(token))
                        {
                            budget.CancelAfter(1600);
                            suggestion = await model.GenerateAsync(text, false, budget.Token);
                        }
                    }
                }
                else
                {
                    if (!blank) return;
                    ChatCue cue = null;
                    if (trigger == Trigger.OpenChat)
                    {
                        cue = await ChatContext.ReadAsync(window, editor, token);
                        if (cue.HasView && cue.Direction == ChatCueDirection.Unknown)
                        {
                            await Task.Delay(135, token);
                            if (!StillCurrent(window, focus, bounds, version, true)) return;
                            cue = await ChatContext.ReadAsync(window, editor, token);
                        }
                        if (!cue.HasView)
                        {
                            if (!StillCurrent(window, focus, bounds, version, true)) return;
                            if (retries > 0)
                            {
                                RetryOpenChat(window, trigger, version);
                                return;
                            }
                        }
                        incoming = cue.ReplyText;
                        messageSignature = cue.LatestSignature;
                        sourceAnchor = cue.LatestText;
                        direction = cue.Direction;
                    }
                    if (!StillCurrent(window, focus, bounds, version, true)) return;
                    suggestion = await ChooseReply(incoming, cue, token);
                }

                if (string.IsNullOrWhiteSpace(suggestion) || token.IsCancellationRequested ||
                    !StillCurrent(window, focus, bounds, version, blank)) return;
                if (!preview.Present(window, ComposerTextArea(window, editor), point, suggestion, true)) return;
                Volatile.Write(ref offer, new Offer
                {
                    Window = window,
                    Focus = focus,
                    WindowBounds = bounds,
                    Editor = editor,
                    Version = version,
                    MessageSignature = messageSignature,
                    SourceAnchor = messageSignature != 0 ? sourceAnchor : null,
                    Direction = direction,
                    TextPosition = point,
                    Text = suggestion,
                    EmptyDraft = blank
                });
            }
            catch (OperationCanceledException) { }
            catch (System.Runtime.InteropServices.ExternalException) { }
            finally
            {
                if (generation == source) generation = null;
                source.Dispose();
            }
        }

        private async Task<string> ChooseReply(string incoming, ChatCue cue, CancellationToken token)
        {
            ChatMessage[] conversation = cue == null ? null : cue.Messages;
            bool followUp = cue != null && cue.Direction == ChatCueDirection.Outgoing;
            if (string.IsNullOrWhiteSpace(incoming))
                return cue == null ? null : SuggestionEngine.ForUnreadableChat(cue.Direction, conversation);

            bool hasContext = conversation != null && conversation.Length > 1;
            string[] style = followUp ? null : history.FindStyleExamples(incoming);
            string fallback = followUp ? SuggestionEngine.FollowUp(incoming)
                : SuggestionEngine.Reply(incoming) ?? SuggestionEngine.ForShortIncoming(incoming);
            bool canUseModel = model != null && model.Available && (hasContext || incoming.Length >= 8);
            if (canUseModel && !warmRequested)
            {
                warmRequested = true;
                model.WarmUp();
            }
            string confirmed = followUp ? SuggestionEngine.SpecificFollowUp(incoming)
                : SuggestionEngine.ReplyToMealInvitation(incoming, conversation, style) ??
                    (hasContext ? SuggestionEngine.ReplyToConfirmedReference(conversation) : null);
            if (!string.IsNullOrWhiteSpace(confirmed)) return confirmed;
            if (canUseModel)
            {
                using (var budget = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    budget.CancelAfter(followUp ? 1250 : hasContext ? 2700 : 1700);
                    string generated;
                    if (followUp) generated = await model.GenerateFollowUpAsync(conversation, budget.Token);
                    else generated = await model.GenerateIncomingReplyAsync(incoming, hasContext ? conversation : null, style, budget.Token);
                    if (!string.IsNullOrWhiteSpace(generated) && generated.Length <= 75 &&
                        !SameIncoming(generated, incoming) &&
                        (!(hasContext || followUp) || SuggestionEngine.UsesKnownReferences(generated, conversation))) return generated;
                }
            }
            return fallback;
        }

        private static Point FirstLine(IntPtr window, Rectangle editor)
        {
            return new Point(editor.Left + Scale(window, 8), editor.Top + Scale(window, 17));
        }

        private bool StillCurrent(IntPtr window, IntPtr focus, Rectangle bounds, int version, bool allowEditorFocus = false)
        {
            if (paused || input.Version != version || Native.GetForegroundWindow() != window || Native.Bounds(window) != bounds)
                return false;
            IntPtr current = Native.Focus(window);
            return current != IntPtr.Zero && (allowEditorFocus || current == focus);
        }

        private void Invalidate()
        {
            due = DateTime.MaxValue;
            copiedMessage = null;
            if (generation != null) generation.Cancel();
            generation = null;
            Hide();
        }

        private void Hide()
        {
            Volatile.Write(ref offer, null);
            preview.Hide();
        }

        private bool CanAccept(IntPtr window)
        {
            Offer active = Volatile.Read(ref offer);
            return active != null && active.Window == window && CurrentOffer(active);
        }

        private bool CurrentOffer(Offer active)
        {
            return StillCurrent(active.Window, active.Focus, active.WindowBounds, active.Version, active.EmptyDraft);
        }

        private async void Accept()
        {
            Offer active = Volatile.Read(ref offer);
            if (active == null || !CurrentOffer(active)) { Hide(); return; }
            Invalidate();
            var source = new CancellationTokenSource();
            generation = source;
            var token = source.Token;
            try
            {
                Native.DwmFlush();
                if (!CurrentOffer(active)) return;
                if (!active.EmptyDraft)
                {
                    if (!Native.Type(active.Window, active.Focus, active.Text)) RestoreOffer(active);
                    return;
                }

                if (active.MessageSignature != 0 &&
                    ChatContext.CurrentMessageSignature(active.Window, active.Editor, active.Direction) != active.MessageSignature)
                {
                    string current = active.SourceAnchor == null ? null :
                        await ChatContext.ReadLatestMessageAsync(active.Window, active.Editor, active.Direction, token);
                    if (!CurrentOffer(active)) return;
                    if (!SameIncoming(current, active.SourceAnchor))
                    {
                        Schedule(Trigger.OpenChat, 90);
                        return;
                    }
                }

                if (!await ConfirmBlank(active, token)) return;
                Point point = FirstLine(active.Window, active.Editor);
                Rectangle area = ComposerTextArea(active.Window, active.Editor);
                if (!Native.CaretIn(active.Window, area))
                {
                    if (!Native.ClickEditor(active.Window, point)) { RestoreOffer(active); return; }
                    await Task.Delay(54, token);
                    if (!CurrentOffer(active)) return;
                }
                IntPtr focus = Native.Focus(active.Window);
                bool queued = Native.Type(active.Window, focus, active.Text);
                // Retry only after two blank readings so a delayed or partial insertion cannot be duplicated.
                await Task.Delay(queued ? 155 : 35, token);
                if (!await ConfirmBlank(active, token)) return;
                await Task.Delay(55, token);
                if (!await ConfirmBlank(active, token)) return;
                if (!Native.CaretIn(active.Window, area))
                {
                    if (!Native.ClickEditor(active.Window, point)) { RestoreOffer(active); return; }
                    await Task.Delay(54, token);
                    if (!CurrentOffer(active)) return;
                }
                focus = Native.Focus(active.Window);
                Native.PostText(active.Window, focus, active.Text);
                await Task.Delay(145, token);
                if (await ConfirmBlank(active, token)) RestoreOffer(active);
            }
            catch (OperationCanceledException) { }
            catch (System.Runtime.InteropServices.ExternalException) { }
            finally
            {
                if (generation == source) generation = null;
                source.Dispose();
            }
        }

        private async Task<bool> ConfirmBlank(Offer active, CancellationToken token)
        {
            if (!CurrentOffer(active)) return false;
            using (var frame = EditorFrame.Capture(active.Window, active.Editor))
                if (frame != null && frame.IsBlank(active.Window)) return true;
            await Task.Delay(48, token);
            if (!CurrentOffer(active)) return false;
            Native.DwmFlush();
            using (var frame = EditorFrame.Capture(active.Window, active.Editor))
                return frame != null && frame.IsBlank(active.Window);
        }

        internal static bool SameIncoming(string observed, string expected)
        {
            return !string.IsNullOrWhiteSpace(observed) && !string.IsNullOrWhiteSpace(expected) &&
                string.Equals(NormalizeIncoming(observed), NormalizeIncoming(expected), StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizeIncoming(string value)
        {
            string normalized = System.Text.RegularExpressions.Regex.Replace(
                value.Normalize(System.Text.NormalizationForm.FormKC), @"[\s。，、,.!?！？]+", " ").Trim();
            return System.Text.RegularExpressions.Regex.Replace(
                normalized, @"(?<=[\u3400-\u9fff]) +(?=[\u3400-\u9fff])", "");
        }

        private void RestoreOffer(Offer active)
        {
            if (CurrentOffer(active) &&
                preview.Present(active.Window, ComposerTextArea(active.Window, active.Editor), active.TextPosition, active.Text, true))
                Volatile.Write(ref offer, active);
        }

        internal static int Scale(IntPtr window, int value)
        {
            uint dpi = Native.GetDpiForWindow(window);
            return (int)Math.Round(value * (dpi == 0 ? 96 : dpi) / 96.0);
        }

        protected override void ExitThreadCore()
        {
            timer.Stop();
            Volatile.Write(ref target, IntPtr.Zero);
            Invalidate();
            input.Dispose();
            if (model != null) model.Dispose();
            tray.Visible = false;
            tray.ContextMenuStrip.Dispose();
            tray.Dispose();
            preview.Dispose();
            timer.Dispose();
            ui.Dispose();
            base.ExitThreadCore();
        }
    }
}
