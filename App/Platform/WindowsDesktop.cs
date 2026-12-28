using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Notch.Platform;

/// 按住右 Ctrl 说话。单按一个键不能走普通的快捷键登记，要自己听键盘。
public sealed unsafe partial class WindowsDesktop : IDesktop
{
    /// 按住这么久才算，免得碰一下就录音。
    private static readonly TimeSpan Hold = TimeSpan.FromMilliseconds(400);
    private const int RightControl = 0xA3, Escape = 0x1B;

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
    [LibraryImport("kernel32", EntryPoint = "GetModuleHandleW")] private static partial nint GetModuleHandle(nint name);
    [LibraryImport("user32", EntryPoint = "GetWindowLongPtrW")] private static partial nint GetWindowLongPtr(nint window, int index);
    [LibraryImport("user32", EntryPoint = "SetWindowLongPtrW")] private static partial nint SetWindowLongPtr(nint window, int index, nint value);

    private static WindowsDesktop? shared;
    private readonly nint hook;
    private readonly DispatcherTimer holding;
    private bool isDown, isTalking;

    public string TalkKey => "右 Ctrl";
    public double TopInset => 0;
    public Microphone Microphone() => new WindowsMicrophone();
    public event Action? TalkStarted;
    public event Action? TalkEnded;
    public event Action? TalkCancelled;

    public WindowsDesktop()
    {
        shared = this;
        holding = new DispatcherTimer { Interval = Hold };
        holding.Tick += (_, _) =>
        {
            holding.Stop();
            isTalking = true;
            TalkStarted?.Invoke();
        };
        hook = SetWindowsHookEx(13, &OnKey, GetModuleHandle(0), 0);
    }

    [UnmanagedCallersOnly]
    private static nint OnKey(int code, nint w, nint l)
    {
        if (code == 0 && l != 0)
        {
            var key = ((KBDLLHOOKSTRUCT*)l)->Key;
            var down = w is 0x100 or 0x104;
            // 这里要马上返回，不然整台电脑打字都会卡。
            if (key is RightControl or Escape || shared?.isDown == true)
                Dispatcher.UIThread.Post(() => shared?.Handle(key, down));
        }
        // 只听不拦，右 Ctrl 原来的用处还在。
        return CallNextHookEx(0, code, w, l);
    }

    private void Handle(int key, bool down)
    {
        if (key == RightControl)
        {
            if (down == isDown) return; // 按住时系统会一直重复报
            isDown = down;
            if (down) { holding.Start(); return; }
            holding.Stop();
            if (!isTalking) return;
            isTalking = false;
            TalkEnded?.Invoke();
        }
        else if (down && isDown)
        {
            // 跟别的键一起按，是在用快捷键，不是要说话。说话时按 Esc 也走这里。
            holding.Stop();
            if (!isTalking) return;
            isTalking = false;
            TalkCancelled?.Invoke();
        }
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
