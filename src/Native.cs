using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace WechatAi
{
    internal static class Native
    {
        internal delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] internal static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] internal static extern IntPtr GetAncestor(IntPtr window, uint flag);
        [DllImport("user32.dll")] internal static extern IntPtr WindowFromPoint(Point p);
        [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("user32.dll")] internal static extern bool GetWindowRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll")] internal static extern uint GetDpiForWindow(IntPtr window);
        [DllImport("user32.dll")] internal static extern bool GetGUIThreadInfo(uint threadId, ref GuiInfo info);
        [DllImport("user32.dll")] internal static extern bool ClientToScreen(IntPtr window, ref Point point);
        [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] internal static extern bool SetProcessDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] internal static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll", SetLastError = true)] internal static extern IntPtr SetWindowsHookEx(int kind, HookProc callback, IntPtr module, uint threadId);
        [DllImport("user32.dll")] internal static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
        [DllImport("user32.dll")] internal static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] internal static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, Input[] inputs, int size);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
        [DllImport("dwmapi.dll")] internal static extern int DwmFlush();

        [StructLayout(LayoutKind.Sequential)]
        internal struct Rect
        {
            internal int Left, Top, Right, Bottom;
            internal Rectangle Rectangle { get { return Rectangle.FromLTRB(Left, Top, Right, Bottom); } }
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct GuiInfo
        {
            internal int Size;
            internal uint Flags;
            internal IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
            internal Rect CaretRect;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct KeyEvent
        {
            internal int Key, Scan, Flags, Time;
            internal UIntPtr ExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MouseEvent
        {
            internal Point Location;
            internal int Data, Flags, Time;
            internal UIntPtr ExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Input
        {
            internal uint Kind;
            internal InputData Data;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputData
        {
            [FieldOffset(0)] internal MouseInput Mouse;
            [FieldOffset(0)] internal KeyInput Key;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MouseInput
        {
            internal int X, Y;
            internal uint Data, Flags, Time;
            internal UIntPtr Extra;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KeyInput
        {
            internal ushort VirtualKey, Scan;
            internal uint Flags, Time;
            internal UIntPtr Extra;
        }

        private static readonly UIntPtr InputTag = new UIntPtr(0x5741494A);
        internal static bool Ours(KeyEvent key) { return key.ExtraInfo == InputTag; }
        internal static bool Ours(MouseEvent mouse) { return mouse.ExtraInfo == InputTag; }
        internal static bool Down(int key) { return (GetAsyncKeyState(key) & 0x8000) != 0; }
        internal static bool AltOrShiftOrWin { get { return Down(0x12) || Down(0x10) || Down(0x5B) || Down(0x5C); } }
        internal static Rectangle Bounds(IntPtr window)
        {
            Rect rect;
            return GetWindowRect(window, out rect) ? rect.Rectangle : Rectangle.Empty;
        }

        internal static bool PointInWindow(IntPtr window, Point point)
        {
            return window != IntPtr.Zero && GetAncestor(WindowFromPoint(point), 2) == window;
        }

        internal static bool WeChat(IntPtr window)
        {
            uint pid;
            GetWindowThreadProcessId(window, out pid);
            if (pid == 0) return false;
            try
            {
                using (var process = Process.GetProcessById((int)pid))
                {
                    return string.Equals(process.ProcessName, "Weixin", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(process.ProcessName, "WeChat", StringComparison.OrdinalIgnoreCase);
                }
            }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
            catch (System.ComponentModel.Win32Exception) { return false; }
        }

        internal static IntPtr Focus(IntPtr window)
        {
            uint pid;
            uint thread = GetWindowThreadProcessId(window, out pid);
            var info = new GuiInfo { Size = Marshal.SizeOf(typeof(GuiInfo)) };
            if (thread == 0 || !GetGUIThreadInfo(thread, ref info) || (info.Flags & 0x1E) != 0) return IntPtr.Zero;
            return info.Focus != IntPtr.Zero && GetAncestor(info.Focus, 2) == window ? info.Focus : IntPtr.Zero;
        }

        internal static bool CaretIn(IntPtr window, Rectangle region)
        {
            uint pid;
            uint thread = GetWindowThreadProcessId(window, out pid);
            var info = new GuiInfo { Size = Marshal.SizeOf(typeof(GuiInfo)) };
            if (thread == 0 || !GetGUIThreadInfo(thread, ref info) || info.Caret == IntPtr.Zero ||
                GetAncestor(info.Caret, 2) != window) return false;
            var point = new Point(info.CaretRect.Left, info.CaretRect.Top);
            return ClientToScreen(info.Caret, ref point) && region.Contains(point);
        }

        internal static bool ClickEditor(IntPtr window, Point point)
        {
            if (GetForegroundWindow() != window || Focus(window) == IntPtr.Zero || !PointInWindow(window, point))
                return false;
            var events = new[] { Move(point), Mouse(0x0002, 0, 0), Mouse(0x0004, 0, 0), Move(Cursor.Position) };
            return SendInput((uint)events.Length, events, Marshal.SizeOf(typeof(Input))) == (uint)events.Length;
        }

        internal static bool Type(IntPtr window, IntPtr focus, string text)
        {
            if (!ValidDraft(text) || GetForegroundWindow() != window || Focus(window) != focus) return false;
            var events = new List<Input>(text.Length * 2);
            foreach (char unit in text)
            {
                events.Add(Unicode(unit, 4));
                events.Add(Unicode(unit, 4 | 2));
            }
            if (GetForegroundWindow() != window || Focus(window) != focus) return false;
            return SendInput((uint)events.Count, events.ToArray(), Marshal.SizeOf(typeof(Input))) == (uint)events.Count;
        }

        internal static bool PostText(IntPtr window, IntPtr focus, string text)
        {
            if (!ValidDraft(text) || focus == IntPtr.Zero || GetForegroundWindow() != window || Focus(window) != focus)
                return false;
            foreach (char unit in text)
                if (!PostMessage(focus, 0x0102, new IntPtr(unit), new IntPtr(1))) return false;
            return true;
        }

        private static bool ValidDraft(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > 180) return false;
            foreach (char unit in text)
                if (char.IsControl(unit)) return false;
            return true;
        }

        private static Input Move(Point point)
        {
            Rectangle desktop = SystemInformation.VirtualScreen;
            int x = (int)(((long)(point.X - desktop.Left) * 65536 + 32768) / desktop.Width);
            int y = (int)(((long)(point.Y - desktop.Top) * 65536 + 32768) / desktop.Height);
            return Mouse(0x0001 | 0x4000 | 0x8000, x, y);
        }

        private static Input Mouse(uint flags, int x, int y)
        {
            return new Input
            {
                Data = new InputData { Mouse = new MouseInput { X = x, Y = y, Flags = flags, Extra = InputTag } }
            };
        }

        private static Input Unicode(char unit, uint flags)
        {
            return new Input
            {
                Kind = 1,
                Data = new InputData { Key = new KeyInput { Scan = unit, Flags = flags, Extra = InputTag } }
            };
        }
    }

    internal sealed class InputWatch : IDisposable
    {
        private readonly Thread thread;
        private readonly Action<Action> dispatch;
        private readonly Func<IntPtr> target;
        private readonly Func<IntPtr, bool> canAccept;
        private readonly Action<int, bool, bool, bool> onKey;
        private readonly Action<Point, bool, IntPtr> onMouse;
        private readonly Action accept;
        private readonly Native.HookProc keyboard, mouse;
        private readonly ManualResetEventSlim ready = new ManualResetEventSlim();
        private Control pump;
        private IntPtr keyboardHook, mouseHook;
        private bool acceptedKey;
        private int shortcutDown;
        private int version;
        internal int Version { get { return Volatile.Read(ref version); } }
        internal bool Available { get { return Volatile.Read(ref keyboardHook) != IntPtr.Zero && Volatile.Read(ref mouseHook) != IntPtr.Zero; } }

        internal InputWatch(Action<Action> dispatch, Func<IntPtr> target, Func<IntPtr, bool> canAccept,
            Action<int, bool, bool, bool> onKey, Action<Point, bool, IntPtr> onMouse, Action accept)
        {
            this.dispatch = dispatch;
            this.target = target;
            this.canAccept = canAccept;
            this.onKey = onKey;
            this.onMouse = onMouse;
            this.accept = accept;
            keyboard = Keyboard;
            mouse = Mouse;
            thread = new Thread(Run) { IsBackground = true, Name = "WeChat AI input" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            ready.Wait();
        }

        private void Run()
        {
            try
            {
                pump = new Control();
                var handle = pump.Handle;
                ready.Set();
                Application.Run();
            }
            finally
            {
                ready.Set();
                ChangeHooks(false);
                if (pump != null) pump.Dispose();
            }
        }

        internal void SetActive(bool active)
        {
            if (pump == null || pump.IsDisposed) return;
            try { pump.BeginInvoke((Action)delegate { ChangeHooks(active); }); }
            catch (InvalidOperationException) { }
        }

        private void ChangeHooks(bool active)
        {
            if (active && !Available)
            {
                IntPtr module = Native.GetModuleHandle(null);
                Volatile.Write(ref keyboardHook, Native.SetWindowsHookEx(13, keyboard, module, 0));
                Volatile.Write(ref mouseHook, Native.SetWindowsHookEx(14, mouse, module, 0));
                if (Available) return;
                active = false;
            }
            if (active) return;
            if (keyboardHook != IntPtr.Zero) Native.UnhookWindowsHookEx(keyboardHook);
            if (mouseHook != IntPtr.Zero) Native.UnhookWindowsHookEx(mouseHook);
            Volatile.Write(ref keyboardHook, IntPtr.Zero);
            Volatile.Write(ref mouseHook, IntPtr.Zero);
            acceptedKey = false;
            shortcutDown = 0;
        }

        private IntPtr Keyboard(int code, IntPtr message, IntPtr data)
        {
            IntPtr selected = target();
            if (code < 0 || (selected == IntPtr.Zero && !acceptedKey && shortcutDown == 0))
                return Native.CallNextHookEx(keyboardHook, code, message, data);
            var key = (Native.KeyEvent)Marshal.PtrToStructure(data, typeof(Native.KeyEvent));
            bool released = (key.Flags & 0x80) != 0;
            if (Native.Ours(key)) return Native.CallNextHookEx(keyboardHook, code, message, data);
            if (key.Key == 9 && acceptedKey)
            {
                if (released)
                {
                    acceptedKey = false;
                    dispatch(accept);
                }
                return new IntPtr(1);
            }
            bool shortcut = key.Key == 'J' || key.Key == 'L';
            if (released && key.Key == shortcutDown)
            {
                shortcutDown = 0;
                return new IntPtr(1);
            }
            IntPtr foreground = Native.GetForegroundWindow();
            if (foreground != IntPtr.Zero && foreground == selected && !released)
            {
                bool control = Native.Down(0x11);
                bool alt = Native.Down(0x12) || (key.Flags & 0x20) != 0;
                bool command = shortcut && control && alt &&
                    !Native.Down(0x10) && !Native.Down(0x5B) && !Native.Down(0x5C);
                if (key.Key == 9 && !Native.Down(0x11) && !Native.AltOrShiftOrWin &&
                    (key.Flags & 0x20) == 0 && canAccept(foreground))
                {
                    acceptedKey = true;
                    return new IntPtr(1);
                }
                // Holding a modifier alone should not remove the visible draft suggestion.
                if (key.Key >= 0x10 && key.Key <= 0x12 || key.Key == 0x5B || key.Key == 0x5C ||
                    key.Key >= 0xA0 && key.Key <= 0xA5)
                    return Native.CallNextHookEx(keyboardHook, code, message, data);
                Interlocked.Increment(ref version);
                if (!command || key.Key != shortcutDown)
                {
                    int value = key.Key;
                    dispatch(delegate { onKey(value, command, control, alt); });
                }
                if (command)
                {
                    shortcutDown = key.Key;
                    return new IntPtr(1);
                }
            }
            return Native.CallNextHookEx(keyboardHook, code, message, data);
        }

        private IntPtr Mouse(int code, IntPtr message, IntPtr data)
        {
            int kind = message.ToInt32();
            if (code >= 0 && (kind == 0x201 || kind == 0x204 || kind == 0x207 || kind == 0x20A || kind == 0x20B || kind == 0x20E))
            {
                IntPtr selected = target();
                if (selected == IntPtr.Zero || Native.GetForegroundWindow() != selected)
                    return Native.CallNextHookEx(mouseHook, code, message, data);
                var mouseEvent = (Native.MouseEvent)Marshal.PtrToStructure(data, typeof(Native.MouseEvent));
                if (Native.Ours(mouseEvent)) return Native.CallNextHookEx(mouseHook, code, message, data);
                var point = mouseEvent.Location;
                IntPtr clicked = kind == 0x201 ? Native.WindowFromPoint(point) : IntPtr.Zero;
                Interlocked.Increment(ref version);
                dispatch(delegate { onMouse(point, kind == 0x201, clicked); });
            }
            return Native.CallNextHookEx(mouseHook, code, message, data);
        }

        public void Dispose()
        {
            if (pump != null && !pump.IsDisposed)
            {
                try { pump.BeginInvoke((Action)Application.ExitThread); }
                catch (InvalidOperationException) { }
            }
            thread.Join(1000);
            if (!thread.IsAlive) ready.Dispose();
        }
    }
}
