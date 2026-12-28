using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Threading;
using Microsoft.Win32;

namespace Notch.Platform;

/// 按住 Ctrl+L 说话。普通的快捷键登记不告诉你什么时候松手，要自己听键盘。
public sealed unsafe partial class WindowsDesktop : IDesktop
{
    private const int L = 0x4C, Enter = 0x0D, Escape = 0x1B, Shift = 0x10, Control = 0x11, Alt = 0x12, LeftControl = 0xA2, RightControl = 0xA3, LeftWin = 0x5B, RightWin = 0x5C;

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct LASTINPUTINFO { public uint Size, Time; }
    [StructLayout(LayoutKind.Sequential)] private struct KBDLLHOOKSTRUCT { public int Key, Scan, Flags, Time; public nint Extra; }

    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetCursorPos(out POINT p);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetLastInputInfo(ref LASTINPUTINFO info);
    [LibraryImport("shell32")] private static partial int SHQueryUserNotificationState(out int state);
    [LibraryImport("user32", EntryPoint = "SetWindowsHookExW")] private static partial nint SetWindowsHookEx(
        int id, delegate* unmanaged<int, nint, nint, nint> handler, nint module, uint thread);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool UnhookWindowsHookEx(nint hook);
    [LibraryImport("user32")] private static partial nint CallNextHookEx(nint hook, int code, nint w, nint l);
    [LibraryImport("user32")] private static partial short GetAsyncKeyState(int key);
    [LibraryImport("kernel32", EntryPoint = "GetModuleHandleW")] private static partial nint GetModuleHandle(nint name);
    [LibraryImport("user32", EntryPoint = "GetWindowLongPtrW")] private static partial nint GetWindowLongPtr(nint window, int index);
    [LibraryImport("user32", EntryPoint = "SetWindowLongPtrW")] private static partial nint SetWindowLongPtr(nint window, int index, nint value);

    private static WindowsDesktop? shared;
    private readonly nint hook;
    // 说完以后 L 可能还没抬起来，那几下也要拦住，不然会打进正在用的软件里。
    private bool isTalking, isHeld;

    public string TalkKey => "Ctrl + L";
    public Avalonia.Size Notch => default;
    public Microphone Microphone() => new WindowsMicrophone();
    public ISpeaker Speaker { get; } = new WindowsSpeaker();

    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private static string Command => $"\"{Environment.ProcessPath}\"";

    /// Windows 的滚动消息里不分手指和惯性。
    public Core.Touch Touch => Core.Touch.Unknown;
    public event Action? TouchEnded { add { } remove { } }
    /// Windows 上窗口自己就在任务栏里。
    public bool HasWindow { set { } }
    /// 记的是别处的那一份（挪过位置了）也算没开。
    public bool? StartsWithSystem
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(Run);
                return string.Equals(key?.GetValue("Notch") as string, Command, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception e) when (IsBlocked(e)) { return false; }
        }
        set
        {
            try
            {
                using var key = Registry.CurrentUser.CreateSubKey(Run);
                if (value == true) key.SetValue("Notch", Command);
                else key.DeleteValue("Notch", false);
            }
            catch (Exception e) when (IsBlocked(e)) { Console.Error.WriteLine($"开机自启没改成：{e.GetType().Name}"); }
        }
    }

    /// 杀毒软件或者公司的电脑可能不让动这里。没改成的话，设置里的开关会自己弹回去。
    private static bool IsBlocked(Exception e) => e is System.Security.SecurityException or UnauthorizedAccessException or IOException;

    public double Top => 0;
    public bool WaitsForAnswer { private get; set; }
    public event Action<bool>? Answered;
    public event Action? TalkStarted;
    public event Action? TalkEnded;
    public event Action? TalkCancelled;

    public WindowsDesktop()
    {
        shared = this;
        hook = SetWindowsHookEx(13, &OnKey, GetModuleHandle(0), 0);
        if (hook == 0) Console.Error.WriteLine($"Ctrl+L 没登记上（{Marshal.GetLastSystemError()}）");
    }

    [UnmanagedCallersOnly]
    private static nint OnKey(int code, nint w, nint l)
    {
        if (code == 0 && l != 0 && shared?.Take(((KBDLLHOOKSTRUCT*)l)->Key, w is 0x100 or 0x104) == true) return 1;
        return CallNextHookEx(0, code, w, l);
    }

    /// 是我们的键就拦下来。这里要马上返回，不然整台电脑打字都会卡，要做的事都放到后面去做。
    private bool Take(int key, bool down)
    {
        static bool Is(int k) => GetAsyncKeyState(k) < 0;
        switch (key)
        {
            case L when !down:
                Finish(TalkEnded);
                var ours = isHeld;
                isHeld = false;
                return ours;
            case L when isHeld:
                return true; // 按住时系统会一直重复报
            case L when Is(Control) && !Is(Shift) && !Is(Alt) && !Is(LeftWin) && !Is(RightWin):
                isHeld = isTalking = true;
                Dispatcher.UIThread.Post(() => TalkStarted?.Invoke());
                return true;
            case Control or LeftControl or RightControl when !down:
                Finish(TalkEnded);
                return false;
            case Escape when down && isTalking:
                Finish(TalkCancelled);
                return true;
            case Enter or Escape when WaitsForAnswer && down && !Is(Control) && !Is(Shift) && !Is(Alt):
                WaitsForAnswer = false;
                swallowed = key;
                Dispatcher.UIThread.Post(() => Answered?.Invoke(key == Enter));
                return true;
            case Enter or Escape when swallowed == key:
                // 按下是我们收的，抬起来和一直按着的也别漏给别的软件。
                if (!down) swallowed = 0;
                return true;
            default:
                return false;
        }
    }

    private int swallowed;

    private void Finish(Action? tell)
    {
        if (!isTalking) return;
        isTalking = false;
        Dispatcher.UIThread.Post(() => tell?.Invoke());
    }

    public (double X, double Y) Cursor => GetCursorPos(out var p) ? (p.X, p.Y) : (-1, -1);

    public TimeSpan Idle
    {
        get
        {
            var info = new LASTINPUTINFO { Size = (uint)sizeof(LASTINPUTINFO) };
            // 开机 49 天后数字会转回零，用无符号相减才不会错。
            return GetLastInputInfo(ref info)
                ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.Time)) : TimeSpan.Zero;
        }
    }

    /// 2 全屏软件，3 全屏游戏，4 正在投影演示。
    public bool IsFullscreen => SHQueryUserNotificationState(out var state) == 0 && state is 2 or 3 or 4;

    public void Prepare(Window window)
    {
        if (window.TryGetPlatformHandle() is not { } handle) return;
        // 点它也不抢焦点，不出现在任务切换里。
        const int style = -20, noActivate = 0x08000000, toolWindow = 0x80;
        SetWindowLongPtr(handle.Handle, style, GetWindowLongPtr(handle.Handle, style) | noActivate | toolWindow);
    }

    public void Dispose()
    {
        if (hook != 0) UnhookWindowsHookEx(hook);
    }
}
