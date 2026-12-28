using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Notch.Platform;

/// 在 Mac 上试用时的那一份：单独按住 Ctrl 说话。
public sealed unsafe partial class MacDesktop : IDesktop
{
    private const string Graphics = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";
    private const string ObjC = "/usr/lib/libobjc.dylib";

    [StructLayout(LayoutKind.Sequential)] private struct Point { public double X, Y; }

    [LibraryImport(Graphics)] private static partial nint CGEventCreate(nint source);
    [LibraryImport(Graphics)] private static partial Point CGEventGetLocation(nint e);
    [LibraryImport(Graphics)] private static partial double CGEventSourceSecondsSinceLastEventType(int state, uint type);
    [LibraryImport(Graphics)] private static partial void CFRelease(nint o);
    [LibraryImport(Graphics)] private static partial ulong CGEventSourceFlagsState(int state);
    [LibraryImport(Graphics)] private static partial uint CGEventSourceCounterForEventType(int state, uint type);
    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)] private static partial nint sel_registerName(string name);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial void Send(nint o, nint selector, nint value);

    private const ulong Control = 0x40000, OtherModifiers = 0x20000 | 0x80000 | 0x100000 | 0x800000;
    private const uint KeyDown = 10, LeftClick = 1, RightClick = 3;
    private readonly HoldKey talk = new();
    private readonly DispatcherTimer watch = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private uint pressed;

    public string TalkKey => "Ctrl";
    public double TopInset => 32;
    public Microphone Microphone() => new MacMicrophone();
    public event Action? TalkStarted { add => talk.Started += value; remove => talk.Started -= value; }
    public event Action? TalkEnded { add => talk.Ended += value; remove => talk.Ended -= value; }
    public event Action? TalkCancelled { add => talk.Cancelled += value; remove => talk.Cancelled -= value; }

    public MacDesktop()
    {
        // 只看 Ctrl 按没按、别的键按过几下，不看按的是什么，所以不用要「输入监控」权限。
        watch.Tick += (_, _) =>
        {
            var flags = CGEventSourceFlagsState(0);
            var count = CGEventSourceCounterForEventType(0, KeyDown)
                + CGEventSourceCounterForEventType(0, LeftClick) + CGEventSourceCounterForEventType(0, RightClick);
            if (!talk.IsDown) pressed = count;
            talk.Set((flags & Control) != 0);
            if (count != pressed || (flags & OtherModifiers) != 0) talk.Interrupt();
        };
        watch.Start();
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

    public void Dispose() => watch.Stop();
}
