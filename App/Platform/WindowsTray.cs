using System.Runtime.InteropServices;

namespace Notch.Platform;

/// 右下角的小图标。菜单用 Windows 自己的：框架画的那种要装一套主题，没装的话弹出来是空的，点不动。
/// 左键右键都弹菜单。窗口、图标、菜单都在界面那个线程上。
public sealed unsafe partial class WindowsTray : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct WNDCLASS
    {
        public uint Style;
        public delegate* unmanaged<nint, uint, nint, nint, nint> Proc;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background;
        public char* Menu, Name;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NOTIFYICONDATA
    {
        public uint Size;
        public nint Window;
        public uint Id, Flags, Message;
        public nint Icon;
        public fixed char Tip[128];
        public uint State, StateMask;
        public fixed char Info[256];
        public uint Version;
        public fixed char InfoTitle[64];
        public uint InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }

    [LibraryImport("user32", EntryPoint = "RegisterClassW", SetLastError = true)] private static partial ushort RegisterClass(WNDCLASS* made);
    [LibraryImport("user32", EntryPoint = "CreateWindowExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)] private static partial nint CreateWindowEx(
        uint ex, string name, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint data);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DestroyWindow(nint window);
    [LibraryImport("user32", EntryPoint = "DefWindowProcW")] private static partial nint DefWindowProc(nint window, uint message, nint w, nint l);
    [LibraryImport("user32", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)] private static partial uint RegisterWindowMessage(string name);
    [LibraryImport("shell32", EntryPoint = "Shell_NotifyIconW")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ShellNotifyIcon(uint what, NOTIFYICONDATA* data);
    [LibraryImport("user32", EntryPoint = "LoadImageW")] private static partial nint LoadImage(nint instance, nint name, uint type, int width, int height, uint flags);
    [LibraryImport("user32", EntryPoint = "LoadIconW")] private static partial nint LoadIcon(nint instance, nint name);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DestroyIcon(nint icon);
    [LibraryImport("user32")] private static partial int GetSystemMetrics(int what);
    [LibraryImport("kernel32", EntryPoint = "GetModuleHandleW")] private static partial nint GetModuleHandle(nint name);
    [LibraryImport("user32")] private static partial nint CreatePopupMenu();
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DestroyMenu(nint menu);
    [LibraryImport("user32", EntryPoint = "AppendMenuW", StringMarshalling = StringMarshalling.Utf16)] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AppendMenu(nint menu, uint flags, nint id, string? text);
    [LibraryImport("user32")] private static partial int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint window, nint extra);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetForegroundWindow(nint window);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetCursorPos(out POINT p);
    [LibraryImport("user32", EntryPoint = "PostMessageW")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool PostMessage(nint window, uint message, nint w, nint l);

    private const uint Told = 0x8001, LeftUp = 0x202, RightUp = 0x205;
    private const uint Add = 0, Delete = 2;

    private static WindowsTray? shared;
    private readonly IReadOnlyList<(string Text, Action? Run)?> items;
    private readonly uint restarted;
    private readonly nint window, icon;
    private readonly Avalonia.Threading.DispatcherTimer again = new() { Interval = TimeSpan.FromSeconds(3) };
    private bool isOpen, isShown;

    /// null 是分隔线，没有 Run 的是灰字。
    public WindowsTray(IReadOnlyList<(string Text, Action? Run)?> items)
    {
        this.items = items;
        shared = this;
        var instance = GetModuleHandle(0);
        fixed (char* name = "Notch.Tray")
        {
            var made = new WNDCLASS { Proc = &OnMessage, Instance = instance, Name = name };
            RegisterClass(&made);
        }
        // 不能用只收消息的那种窗口：任务栏重开时的通知发不到它。
        window = CreateWindowEx(0x80, "Notch.Tray", "Notch", 0x80000000, 0, 0, 0, 0, 0, 0, instance, 0);
        restarted = RegisterWindowMessage("TaskbarCreated");
        // 32512 是打包时放进 exe 里的那个图标。
        icon = LoadImage(instance, 32512, 1, GetSystemMetrics(49), GetSystemMetrics(50), 0);
        if (window == 0) { Console.Error.WriteLine($"小图标没做成（{Marshal.GetLastSystemError()}）"); return; }
        // 刚开机时任务栏可能还没准备好，过一会儿再放。
        again.Tick += (_, _) => Show();
        Show();
    }

    private void Show()
    {
        isShown = Tell(Add);
        if (isShown) again.Stop(); else again.Start();
    }

    private bool Tell(uint what)
    {
        var data = new NOTIFYICONDATA { Size = (uint)sizeof(NOTIFYICONDATA), Window = window, Id = 1, Flags = 7, Message = Told, Icon = icon != 0 ? icon : LoadIcon(0, 32512) };
        "Notch".CopyTo(new Span<char>(data.Tip, 128));
        return ShellNotifyIcon(what, &data);
    }

    [UnmanagedCallersOnly]
    private static nint OnMessage(nint window, uint message, nint w, nint l)
    {
        // 这里面出错会让整个软件退掉，都要接住。
        try
        {
            if (shared is { } tray && window == tray.window && window != 0)
            {
                if (message == Told && (uint)(l & 0xFFFF) is LeftUp or RightUp) { tray.Open(); return 0; }
                if (message == tray.restarted) { tray.Show(); return 0; }
            }
        }
        catch (Exception e) { Console.Error.WriteLine($"小图标出错：{e}"); }
        return DefWindowProc(window, message, w, l);
    }

    private void Open()
    {
        if (isOpen) return;
        isOpen = true;
        var menu = CreatePopupMenu();
        var chosen = 0;
        try
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (items[i] is { } item) AppendMenu(menu, item.Run is null ? 1u : 0u, i + 1, item.Text);
                else AppendMenu(menu, 0x800, 0, null);
            }
            GetCursorPos(out var at);
            // 不先拿到前面来，点别处菜单不会收。
            SetForegroundWindow(window);
            // 不发消息，直接把选了第几个还回来；左右键都能选。
            chosen = TrackPopupMenuEx(menu, 0x100 | 0x80 | 0x2, at.X, at.Y, window, 0);
            PostMessage(window, 0, 0, 0);
        }
        finally
        {
            DestroyMenu(menu);
            isOpen = false;
        }
        Core.Log.Note($"点了小图标，选了第 {chosen} 个");
        // 等这条消息走完再办，免得在里面就把自己关了。
        if (chosen > 0 && items[chosen - 1]?.Run is { } run) Avalonia.Threading.Dispatcher.UIThread.Post(run);
    }

    public void Dispose()
    {
        again.Stop();
        if (window == 0) return;
        if (isShown) Tell(Delete);
        shared = null;
        DestroyWindow(window);
        if (icon != 0) DestroyIcon(icon);
    }
}
