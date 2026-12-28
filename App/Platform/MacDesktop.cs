using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Notch.Platform;

/// 在 Mac 上试用时的那一份：按住 Ctrl+L 说话。
/// likeMac 是贴着真刘海（--notch）；不然是 Windows 上的样子。
public sealed unsafe partial class MacDesktop(bool likeMac) : IDesktop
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
    [LibraryImport(Carbon)] private static partial int GetEventParameter(
        nint e, uint name, uint type, nint actualType, nuint size, nint actualSize, KeyID* value);
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public double X, Y, Width, Height; }
    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)] private static partial nint sel_registerName(string name);
    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)] private static partial nint objc_getClass(string name);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial nint Get(nint o, nint selector);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial Rect GetRect(nint o, nint selector);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial void Send(nint o, nint selector, nint value);

    private const uint Talk = 1, Yes = 2, YesToo = 3, No = 4;
    private static MacDesktop? shared;
    private readonly List<nint> answerKeys = [];
    private nint talkKey;

    public string TalkKey => "Ctrl + L";

    private static nint Screen => Get(Get(objc_getClass("NSScreen"), sel_registerName("screens")), sel_registerName("firstObject"));

    /// 每次现量：换了显示器、改了缩放都跟得上。
    public Avalonia.Size Notch
    {
        get
        {
            if (!likeMac || Screen is not (not 0 and var screen)) return default;
            var height = GetRect(screen, sel_registerName("safeAreaInsets")).X; // 四个数，头一个是上边
            var left = GetRect(screen, sel_registerName("auxiliaryTopLeftArea"));
            var right = GetRect(screen, sel_registerName("auxiliaryTopRightArea"));
            return height > 0 && right.X > left.X + left.Width ? new(right.X - left.X - left.Width, height) : default;
        }
    }

    /// 菜单栏多高。那一条加上真刘海会挡住东西，Windows 上没有，所以把它的下边当成屏幕顶上。
    public double Top
    {
        get
        {
            if (likeMac || Screen is not (not 0 and var screen)) return 0;
            var whole = GetRect(screen, sel_registerName("frame"));
            var free = GetRect(screen, sel_registerName("visibleFrame"));
            return whole.Y + whole.Height - free.Y - free.Height;
        }
    }

    public Microphone Microphone() => new MacMicrophone();
    public ISpeaker Speaker { get; } = new MacSpeaker();
    public bool? StartsWithSystem { get => null; set { } }

    public event Action? TouchEnded;

    [StructLayout(LayoutKind.Sequential)] private struct Block { public nint Class; public int Flags, Reserved; public nint Invoke; public nint* About; }
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial nint Watch(nint o, nint selector, ulong mask, Block* handler);

    /// 手指离开那一下没有位移，Avalonia 不往外传，只能自己听。听的那段代码要包成系统认的 block，一直用着，不释放。
    private static void WatchTouch()
    {
        var about = (nint*)NativeMemory.Alloc(2, (nuint)sizeof(nint));
        (about[0], about[1]) = (0, sizeof(Block));
        var block = (Block*)NativeMemory.Alloc((nuint)sizeof(Block));
        *block = new()
        {
            Class = NativeLibrary.GetExport(NativeLibrary.Load("/usr/lib/libSystem.B.dylib"), "_NSConcreteGlobalBlock"),
            Flags = 1 << 28, Invoke = (nint)(delegate* unmanaged<nint, nint, nint>)&OnScroll, About = about,
        };
        _ = Watch(objc_getClass("NSEvent"), sel_registerName("addLocalMonitorForEventsMatchingMask:handler:"), 1 << 22, block);
    }

    [UnmanagedCallersOnly]
    private static nint OnScroll(nint block, nint e)
    {
        // 8 是抬起，16 是被打断。
        if ((Get(e, sel_registerName("phase")) & 24) != 0) Dispatcher.UIThread.Post(() => shared?.TouchEnded?.Invoke(), DispatcherPriority.Input);
        return e;
    }

    public Core.Touch Touch
    {
        get
        {
            var app = Get(objc_getClass("NSApplication"), sel_registerName("sharedApplication"));
            var e = Get(app, sel_registerName("currentEvent"));
            const nint scroll = 22;
            if (e == 0 || Get(e, sel_registerName("type")) != scroll) return Core.Touch.Unknown;
            if (Get(e, sel_registerName("momentumPhase")) != 0) return Core.Touch.Coasting;
            var phase = Get(e, sel_registerName("phase"));
            // 1 是刚放上来，4 是在动；鼠标滚轮没有这个，是 0。
            return phase == 0 ? Core.Touch.Unknown : (phase & 1) != 0 ? Core.Touch.Began : Core.Touch.Moving;
        }
    }

    /// 平时不进程序坞。设置开着时露出来，去浏览器抄完密码才切得回来。
    public bool HasWindow
    {
        set
        {
            var app = Get(objc_getClass("NSApplication"), sel_registerName("sharedApplication"));
            Send(app, sel_registerName("setActivationPolicy:"), value ? 0 : 1);
            if (value) Send(app, sel_registerName("activateIgnoringOtherApps:"), 1);
        }
    }

    public event Action? TalkStarted;
    public event Action? TalkEnded;
    // Mac 上只是试用，没接 Esc 取消。
    public event Action? TalkCancelled { add { } remove { } }
    public event Action<bool>? Answered;

    /// 登记快捷键，开始用。
    public void Start()
    {
        shared = this;
        WatchTouch();
        const uint keyboard = 0x6B657962; // 'keyb'
        var types = stackalloc EventType[] { new() { Class = keyboard, Kind = 5 }, new() { Class = keyboard, Kind = 6 } };
        if (InstallEventHandler(GetApplicationEventTarget(), &OnKey, 2, types, 0, out _) != 0
            || (talkKey = Register(37, 0x1000, Talk)) == 0)
            Console.Error.WriteLine("Ctrl+L 没登记上，可能被别的软件占了");
    }

    private static nint Register(uint key, uint modifiers, uint id) =>
        RegisterEventHotKey(key, modifiers, new() { Signature = 0x4E544348, Id = id }, GetApplicationEventTarget(), 0, out var reference) == 0 ? reference : 0;

    public bool WaitsForAnswer
    {
        set
        {
            foreach (var key in answerKeys) _ = UnregisterEventHotKey(key);
            answerKeys.Clear();
            if (!value) return;
            // 两个回车和 Esc，只在等的这几秒登记，等完马上还回去。
            foreach (var (key, id) in new[] { (36u, Yes), (76u, YesToo), (53u, No) })
                if (Register(key, 0, id) is not 0 and var reference) answerKeys.Add(reference);
                else Console.Error.WriteLine("回车或 Esc 没登记上，只能用鼠标点");
        }
    }

    [UnmanagedCallersOnly]
    private static int OnKey(nint next, nint e, nint data)
    {
        var isDown = GetEventKind(e) == 5;
        KeyID which;
        // '----' 里放的是 'hkid'。
        if (GetEventParameter(e, 0x2D2D2D2D, 0x686B6964, 0, (nuint)sizeof(KeyID), 0, &which) != 0) return 0;
        var id = which.Id;
        Dispatcher.UIThread.Post(() =>
        {
            if (id == Talk) (isDown ? shared?.TalkStarted : shared?.TalkEnded)?.Invoke();
            else if (isDown) shared?.Answered?.Invoke(id != No);
        });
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
        WaitsForAnswer = false;
        if (talkKey != 0) _ = UnregisterEventHotKey(talkKey);
    }
}
