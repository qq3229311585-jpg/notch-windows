using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Notch.Platform;

/// 在 Mac 上试用时的那一份：按住 Ctrl+L 说话。
public sealed unsafe partial class MacDesktop : IDesktop
{
    private const string Carbon = "/System/Library/Frameworks/Carbon.framework/Carbon";
    private const string Graphics = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";
    private const string ObjC = "/usr/lib/libobjc.dylib";

    [StructLayout(LayoutKind.Sequential)] private struct Point { public double X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct KeyID { public uint Signature, Id; }
    [StructLayout(LayoutKind.Sequential)] private struct EventType { public uint Class, Kind; }

    [LibraryImport(Graphics)] private static partial nint CGEventCreate(nint source);
    [LibraryImport(Graphics)] private static partial Point CGEventGetLocation(nint e);
    [LibraryImport(Graphics)] private static partial double CGEventSourceSecondsSinceLastEventType(int state, uint type);
    [LibraryImport(Graphics)] private static partial void CFRelease(nint o);
    [LibraryImport(Carbon)] private static partial nint GetApplicationEventTarget();
    [LibraryImport(Carbon)] private static partial int InstallEventHandler(
        nint target, delegate* unmanaged<nint, nint, nint, int> handler, uint count, EventType* types, nint data, out nint reference);
    [LibraryImport(Carbon)] private static partial int RegisterEventHotKey(
        uint key, uint modifiers, KeyID id, nint target, uint options, out nint reference);
    [LibraryImport(Carbon)] private static partial int UnregisterEventHotKey(nint reference);
    [LibraryImport(Carbon)] private static partial uint GetEventKind(nint e);
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public double X, Y, Width, Height; }
    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)] private static partial nint sel_registerName(string name);
    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)] private static partial nint objc_getClass(string name);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial nint Get(nint o, nint selector);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial Rect GetRect(nint o, nint selector);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial void Send(nint o, nint selector, nint value);

    private static MacDesktop? shared;
    private readonly nint hotKey;

    public string TalkKey => "Ctrl + L";
    /// 每次现量：换了显示器、改了缩放都跟得上。
    public Avalonia.Size Notch
    {
        get
        {
            var screens = Get(objc_getClass("NSScreen"), sel_registerName("screens"));
            var screen = Get(screens, sel_registerName("firstObject"));
            if (screen == 0) return default;
            var height = GetRect(screen, sel_registerName("safeAreaInsets")).X; // 四个数，头一个是上边
            var left = GetRect(screen, sel_registerName("auxiliaryTopLeftArea"));
            var right = GetRect(screen, sel_registerName("auxiliaryTopRightArea"));
            return height > 0 && right.X > left.X + left.Width ? new(right.X - left.X - left.Width, height) : default;
        }
    }
    public Microphone Microphone() => new MacMicrophone();
    public event Action? TalkStarted;
    public event Action? TalkEnded;
    // Mac 上只是试用，没接 Esc 取消。
    public event Action? TalkCancelled { add { } remove { } }

    public MacDesktop()
    {
        shared = this;
        const uint keyboard = 0x6B657962; // 'keyb'
        var types = stackalloc EventType[] { new() { Class = keyboard, Kind = 5 }, new() { Class = keyboard, Kind = 6 } };
        Check(InstallEventHandler(GetApplicationEventTarget(), &OnKey, 2, types, 0, out _));
        Check(RegisterEventHotKey(37, 0x1000, new() { Signature = 0x4E544348, Id = 1 }, GetApplicationEventTarget(), 0, out hotKey));
    }

    private static void Check(int status)
    {
        if (status != 0) Console.Error.WriteLine($"Ctrl+L 没登记上（{status}），可能被别的软件占了");
    }

    [UnmanagedCallersOnly]
    private static int OnKey(nint next, nint e, nint data)
    {
        var isDown = GetEventKind(e) == 5;
        Dispatcher.UIThread.Post(() => (isDown ? shared?.TalkStarted : shared?.TalkEnded)?.Invoke());
        return 0;
    }

    public (double X, double Y) Cursor
    {
        get
        {
            var e = CGEventCreate(0);
            if (e == 0) return (-1, -1);
            var p = CGEventGetLocation(e);
            CFRelease(e);
            return (p.X, p.Y);
        }
    }

    public TimeSpan Idle => TimeSpan.FromSeconds(CGEventSourceSecondsSinceLastEventType(0, uint.MaxValue));

    // 全屏的规矩要到 Windows 上试才算数。
    public bool IsFullscreen => false;

    public void Prepare(Window window)
    {
        if (window.TryGetPlatformHandle() is not { } handle) return;
        // 高过菜单栏，每个桌面都在。
        Send(handle.Handle, sel_registerName("setLevel:"), 26);
        Send(handle.Handle, sel_registerName("setCollectionBehavior:"), 1 | 16 | 256);
    }

    public void Dispose()
    {
        if (hotKey != 0) UnregisterEventHotKey(hotKey);
    }
}
