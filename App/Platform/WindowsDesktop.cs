using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Threading;
using Microsoft.Win32;
using Notch.Core;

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
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; public readonly Area Area => new(Left, Top, Right, Bottom); }
    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int Size; public RECT Screen, Work; public int Flags; }

    [LibraryImport("shell32")] private static partial int SHQueryUserNotificationState(out int state);
    [LibraryImport("user32")] private static partial nint MonitorFromPoint(POINT p, uint flags);
    [LibraryImport("user32", EntryPoint = "GetMonitorInfoW")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetMonitorInfo(nint monitor, ref MONITORINFO info);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool EnumWindows(delegate* unmanaged<nint, nint, int> each, nint data);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsWindowVisible(nint window);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsIconic(nint window);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsZoomed(nint window);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetWindowRect(nint window, out RECT rect);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [LibraryImport("user32")] private static partial uint GetWindowThreadProcessId(nint window, out uint process);
    [LibraryImport("user32", EntryPoint = "GetClassNameW")] private static partial int GetClassName(nint window, char* name, int length);
    [LibraryImport("user32")] private static partial int SetWindowRgn(nint window, nint region, [MarshalAs(UnmanagedType.Bool)] bool redraws);
    [LibraryImport("gdi32")] private static partial nint CreateRectRgn(int left, int top, int right, int bottom);
    [LibraryImport("user32")] private static partial nint GetDC(nint window);
    [LibraryImport("user32")] private static partial int ReleaseDC(nint window, nint context);
    [LibraryImport("gdi32")] private static partial uint GetPixel(nint context, int x, int y);
    [LibraryImport("dwmapi")] private static partial int DwmGetWindowAttribute(nint window, int what, out int value, int size);
    [LibraryImport("dwmapi")] private static partial int DwmSetWindowAttribute(nint window, int what, ref int value, int size);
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

    internal const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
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

    /// 固定大小的窗口万一在哪台电脑上显示不对，用 --old-window 打开就退回老办法。
    private readonly bool isOld;

    public WindowsDesktop(bool isOld)
    {
        this.isOld = isOld;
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

    private const int Style = -16, ExStyle = -20;
    private const nint Caption = 0xC00000, NoActivate = 0x08000000, ToolWindow = 0x80, Transparent = 0x20;

    private long? askedAt;
    private bool isFullscreen;
    private string blocker = "";

    /// 只看主屏幕。系统现成的那个问法不分屏幕，别的屏幕全屏放电影时，主屏幕上也会跟着不出来。
    public bool IsFullscreen
    {
        get
        {
            // 要把开着的窗口都看一遍，不用每次都看。
            if (askedAt is { } last && Environment.TickCount64 - last < 400) return isFullscreen;
            askedAt = Environment.TickCount64;
            var info = new MONITORINFO { Size = sizeof(MONITORINFO) };
            if (!GetMonitorInfo(MonitorFromPoint(default, 1), ref info)) return isFullscreen = false;
            seen.Clear();
            EnumWindows(&OnWindow, 0);
            var at = Fullscreen.Find(info.Screen.Area, info.Work.Area, [.. seen.Select(s => s.Pane)]);
            // 2 全屏软件，3 全屏游戏，4 正在投影演示。两边都说有才算：有的软件盖着一整块看不见的窗口，光看大小会认错。
            var isAnywhere = SHQueryUserNotificationState(out var state) == 0 && state is 2 or 3 or 4;
            var now = $"系统说 {state}，主屏幕上{(at < 0 ? "没有" : $"是 {Name(seen[at].Window)} {seen[at].Pane}")}";
            if (now != blocker) Log.Note($"全屏：{now}");
            blocker = now;
            return isFullscreen = isAnywhere && at >= 0;
        }
    }

    /// 从最上面的开始。
    private static readonly List<(nint Window, Pane Pane)> seen = [];

    /// 桌面、任务栏、开始菜单、输入法这些也有整个屏幕大，不算。
    private static readonly HashSet<string> Shells = ["Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow",
        "XamlExplorerHostIslandWindow", "MultitaskingViewFrame", "ForegroundStaging", "EdgeUiInputTopWndClass"];

    [UnmanagedCallersOnly]
    private static int OnWindow(nint window, nint data)
    {
        const int cloaked = 14;
        if (!IsWindowVisible(window) || IsIconic(window)) return 1;
        // 显卡、录屏软件常盖着一层看不见的，鼠标能穿过去或者点了不理。
        if ((GetWindowLongPtr(window, ExStyle) & (Transparent | NoActivate | ToolWindow)) != 0) return 1;
        if (DwmGetWindowAttribute(window, cloaked, out var isCloaked, sizeof(int)) == 0 && isCloaked != 0) return 1;
        _ = GetWindowThreadProcessId(window, out var process);
        if (process == Environment.ProcessId || !GetWindowRect(window, out var rect) || Shells.Contains(Class(window))) return 1;
        seen.Add((window, new(rect.Area, (GetWindowLongPtr(window, Style) & Caption) == Caption, IsZoomed(window))));
        return 1;
    }

    private static string Class(nint window)
    {
        var name = stackalloc char[128];
        return new string(name, 0, GetClassName(window, name, 128));
    }

    /// 是哪个软件的窗口。不记窗口标题，那里面可能有聊天和网页的内容。
    private static string Name(nint window)
    {
        _ = GetWindowThreadProcessId(window, out var process);
        try
        {
            using var owner = System.Diagnostics.Process.GetProcessById((int)process);
            return $"{owner.ProcessName} [{Class(window)}]";
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return $"[{Class(window)}]"; }
    }

    public void Prepare(Window window)
    {
        if (window.TryGetPlatformHandle() is not { } handle) return;
        // 出来、藏起来都不要系统自己的淡入淡出。
        var isOff = 1;
        _ = DwmSetWindowAttribute(handle.Handle, 3, ref isOff, sizeof(int));
        // 点它也不抢焦点，不出现在任务切换里。
        SetWindowLongPtr(handle.Handle, ExStyle, GetWindowLongPtr(handle.Handle, ExStyle) | NoActivate | ToolWindow);
    }

    public bool CanTrim(Window window) => !isOld;

    public void Trim(Window window, Avalonia.PixelRect? kept)
    {
        if (window.TryGetPlatformHandle() is not { } handle) return;
        // 交给系统以后就归它管，不用自己收。
        var region = kept is { } k ? CreateRectRgn(k.X, k.Y, k.Right, k.Bottom) : 0;
        if (SetWindowRgn(handle.Handle, region, true) == 0) Console.Error.WriteLine($"窗口没裁成（{Marshal.GetLastSystemError()}）");
    }

    public bool? IsBlack(int x, int y)
    {
        var screen = GetDC(0);
        if (screen == 0) return null;
        var color = GetPixel(screen, x, y);
        _ = ReleaseDC(0, screen);
        // 取不到时是全 1。
        if (color == uint.MaxValue) return null;
        return (color & 0xFF) + (color >> 8 & 0xFF) + (color >> 16 & 0xFF) < 24;
    }

    public void Hold(Window window, Avalonia.PixelRect to)
    {
        const uint noOrder = 4, noActivate = 0x10;
        if (window.TryGetPlatformHandle() is not { } handle || !GetWindowRect(handle.Handle, out var rect)) return;
        var (width, height) = (rect.Right - rect.Left, rect.Bottom - rect.Top);
        if ((rect.Left, rect.Top) == (to.X, to.Y) && Math.Abs(width - to.Width) <= 1 && Math.Abs(height - to.Height) <= 1) return;
        Log.Note($"窗口不对，挪正：{rect.Area} → {to}");
        SetWindowPos(handle.Handle, 0, to.X, to.Y, to.Width, to.Height, noOrder | noActivate);
    }

    public string Describe(Window window)
    {
        if (window.TryGetPlatformHandle() is not { } handle) return "没有窗口";
        GetWindowRect(handle.Handle, out var rect);
        return $"系统看到的：{rect.Area}，显示 {IsWindowVisible(handle.Handle)}，样式 {GetWindowLongPtr(handle.Handle, ExStyle):X}";
    }

    public void Dispose()
    {
        if (hook != 0) UnhookWindowsHookEx(hook);
    }
}
