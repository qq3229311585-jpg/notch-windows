using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Notch.Core;

namespace Notch.Platform;

/// 看哪个软件在出声：问 Windows 每个软件现在音量条多高。只看有没有声音，不录音，什么都不存。
public sealed unsafe partial class WindowsEars : IDisposable
{
    // 下面几个接口照系统里的先后写，用不到的也要占着位置。
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevices { [PreserveSig] int EnumAudioEndpoints(int flow, int states, out IDeviceList list); }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDeviceList
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice { [PreserveSig] int Activate(in Guid what, int context, nint parameters, [MarshalAs(UnmanagedType.IUnknown)] out object made); }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISessions
    {
        void GetAudioSessionControl();
        void GetSimpleAudioVolume();
        [PreserveSig] int GetSessionEnumerator(out ISessionList list);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISessionList
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISession
    {
        [PreserveSig] int GetState(out int state);
        void GetDisplayName();
        void SetDisplayName();
        void GetIconPath();
        void SetIconPath();
        void GetGroupingParam();
        void SetGroupingParam();
        void RegisterAudioSessionNotification();
        void UnregisterAudioSessionNotification();
        void GetSessionIdentifier();
        void GetSessionInstanceIdentifier();
        [PreserveSig] int GetProcessId(out uint process);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMeter { [PreserveSig] int GetPeakValue(out float peak); }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public int Size, Width, Height;
        public short Planes, Bits;
        public int Compression, ImageSize, X, Y, Used, Important, Colors;
    }

    [LibraryImport("shell32", EntryPoint = "SHDefExtractIconW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHDefExtractIcon(string file, int index, uint flags, out nint large, nint small, uint size);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DrawIconEx(nint context, int x, int y, nint icon, int width, int height, uint frame, nint brush, uint flags);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DestroyIcon(nint icon);
    [LibraryImport("gdi32")] private static partial nint CreateCompatibleDC(nint context);
    [LibraryImport("gdi32")] private static partial nint CreateDIBSection(nint context, BITMAPINFOHEADER* info, uint usage, out byte* bits, nint section, uint offset);
    [LibraryImport("gdi32")] private static partial nint SelectObject(nint context, nint thing);
    [LibraryImport("gdi32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeleteObject(nint thing);
    [LibraryImport("gdi32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeleteDC(nint context);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool EnumWindows(delegate* unmanaged<nint, nint, int> each, nint data);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsWindowVisible(nint window);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsIconic(nint window);
    [LibraryImport("user32", EntryPoint = "GetWindowTextLengthW")] private static partial int GetWindowTextLength(nint window);
    [LibraryImport("user32", EntryPoint = "GetWindowLongPtrW")] private static partial nint GetWindowLongPtr(nint window, int index);
    [LibraryImport("user32")] private static partial uint GetWindowThreadProcessId(nint window, out uint process);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ShowWindow(nint window, int how);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetForegroundWindow(nint window);

    private const int Playing = 0, Recording = 1, Active = 1;
    /// 比这还小就是没声音。
    private const float Silence = 0.0005f;

    private readonly Loud loud = new();
    private readonly CancellationTokenSource stop = new();
    private readonly Dictionary<string, byte[]?> icons = new(StringComparer.OrdinalIgnoreCase);
    private volatile bool isWanted;
    private string? shown, trouble;

    /// 换了一个、停了。不在界面那个线程上。
    public event Action<MediaSession?>? Changed;

    public WindowsEars() => new Thread(Listen) { IsBackground = true, Name = "听谁在出声" }.Start();

    /// 系统有播放信息、或者设置里不露的时候就不用听。
    public bool IsWanted { set => isWanted = value; }

    private void Listen()
    {
        while (!stop.Token.WaitHandle.WaitOne(500))
            try
            {
                if (!isWanted) { loud.Reset(); Tell(null); continue; }
                Tell(loud.Update(Now(), DateTimeOffset.Now));
                trouble = null;
            }
            catch (Exception e)
            {
                // 拔耳机、换音箱的那一下会报错，下一次再看。同一个错只记一遍。
                if (trouble != e.Message) Console.Error.WriteLine($"听不到谁在出声：{trouble = e.Message}");
            }
    }

    private void Tell(string? app)
    {
        if (app == shown) return;
        shown = app;
        Log.Note($"出声的：{app ?? "没有"}");
        Changed?.Invoke(app is null ? null : Loud.Session(app, IconOf(app)));
    }

    /// 每个音箱、耳机都看，软件不一定用默认的那个。
    private static List<Noise> Now()
    {
        var found = new List<Noise>();
        var devices = (IDevices)Activator.CreateInstance(Type.GetTypeFromCLSID(new("BCDE0395-E52F-467C-8E3D-C4579291692E"))!)!;
        try
        {
            foreach (var flow in new[] { Playing, Recording })
            {
                // 没有认识的在出声，就不用管谁在用麦克风。
                if (flow == Recording && !found.Any(n => MediaApps.IsPlayer(n.App))) break;
                Marshal.ThrowExceptionForHR(devices.EnumAudioEndpoints(flow, Active, out var list));
                try
                {
                    list.GetCount(out var count);
                    for (var i = 0u; i < count; i++)
                    {
                        if (list.Item(i, out var device) != 0) continue;
                        try { Look(device, flow == Recording, found); }
                        finally { Marshal.ReleaseComObject(device); }
                    }
                }
                finally { Marshal.ReleaseComObject(list); }
            }
        }
        finally { Marshal.ReleaseComObject(devices); }
        return found;
    }

    private static void Look(IDevice device, bool isMicrophone, List<Noise> found)
    {
        const int anywhere = 23;
        if (device.Activate(typeof(ISessions).GUID, anywhere, 0, out var made) != 0) return;
        try
        {
            if (((ISessions)made).GetSessionEnumerator(out var list) != 0) return;
            try
            {
                list.GetCount(out var count);
                for (var i = 0; i < count; i++)
                {
                    if (list.GetSession(i, out var one) != 0) continue;
                    try
                    {
                        var session = (ISession)one;
                        // 系统提示音那条没有软件，编号是 0。
                        if (session.GetState(out var state) != 0 || state != Active || session.GetProcessId(out var id) < 0 || id == 0) continue;
                        // 麦克风开着就算，不看有没有在说话。
                        if (!isMicrophone && (((IMeter)one).GetPeakValue(out var peak) != 0 || peak < Silence)) continue;
                        if (NameOf(id) is { } name) found.Add(new(name, !isMicrophone, isMicrophone));
                    }
                    finally { Marshal.ReleaseComObject(one); }
                }
            }
            finally { Marshal.ReleaseComObject(list); }
        }
        finally { Marshal.ReleaseComObject(made); }
    }

    private static string? NameOf(uint id)
    {
        try
        {
            using var process = Process.GetProcessById((int)id);
            return process.ProcessName + ".exe";
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
    }

    /// 软件自己的图标，取不到就是 null，会画个音符。
    private byte[]? IconOf(string app)
    {
        if (icons.TryGetValue(app, out var known)) return known;
        try
        {
            foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(app)))
                using (process)
                    try
                    {
                        if (process.MainModule?.FileName is { } path && Draw(path) is { } icon) return icons[app] = icon;
                    }
                    // 有的进程不让看，换同一个软件的下一个。
                    catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        }
        catch (Exception e) { Console.Error.WriteLine($"取不到图标：{e.GetType().Name}"); }
        return icons[app] = null;
    }

    private static byte[]? Draw(string path)
    {
        const int side = 64;
        if (SHDefExtractIcon(path, 0, 0, out var icon, 0, side) != 0 || icon == 0) return null;
        var context = CreateCompatibleDC(0);
        // 高写成负的，第一行才在上面。
        var info = new BITMAPINFOHEADER { Size = sizeof(BITMAPINFOHEADER), Width = side, Height = -side, Planes = 1, Bits = 32 };
        var picture = CreateDIBSection(context, &info, 0, out var bits, 0, 0);
        try
        {
            if (context == 0 || picture == 0) return null;
            var old = SelectObject(context, picture);
            new Span<byte>(bits, side * side * 4).Clear();
            var isDrawn = DrawIconEx(context, 0, 0, icon, side, side, 0, 0, 3);
            SelectObject(context, old);
            if (!isDrawn) return null;
            var pixels = new Span<uint>(bits, side * side);
            // 很老的图标没有透明度，画出来全是透明的，有颜色的地方补上。
            if (pixels.IndexOfAnyInRange(0x01000000u, uint.MaxValue) < 0)
                foreach (ref var pixel in pixels) if (pixel != 0) pixel |= 0xFF000000;
            using var bitmap = new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Premul, (nint)bits, new PixelSize(side, side), new Vector(96, 96), side * 4);
            var stream = new MemoryStream();
            bitmap.Save(stream, new PngBitmapEncoderOptions());
            return stream.ToArray();
        }
        finally
        {
            if (picture != 0) DeleteObject(picture);
            if (context != 0) DeleteDC(context);
            DestroyIcon(icon);
        }
    }

    /// 从最上面的开始。
    private static readonly List<nint> windows = [];

    [UnmanagedCallersOnly]
    private static int OnWindow(nint window, nint data)
    {
        const int exStyle = -20, toolWindow = 0x80;
        if (IsWindowVisible(window) && GetWindowTextLength(window) > 0 && (GetWindowLongPtr(window, exStyle) & toolWindow) == 0) windows.Add(window);
        return 1;
    }

    /// 回到那个软件最近用过的窗口。
    public static void Front(string app)
    {
        windows.Clear();
        EnumWindows(&OnWindow, 0);
        foreach (var window in windows)
        {
            _ = GetWindowThreadProcessId(window, out var id);
            if (!string.Equals(NameOf(id), app, StringComparison.OrdinalIgnoreCase)) continue;
            const int restore = 9;
            if (IsIconic(window)) ShowWindow(window, restore);
            if (!SetForegroundWindow(window)) Log.Note("那个窗口没能拿到前面来");
            return;
        }
    }

    public void Dispose() => stop.Cancel();
}
