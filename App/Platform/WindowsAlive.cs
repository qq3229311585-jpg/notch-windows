using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Notch.Platform;

/// 一直在后台：只有用户点了退出才退。崩了就自己重新打开。
public static partial class WindowsAlive
{
    [LibraryImport("kernel32", StringMarshalling = StringMarshalling.Utf16)] private static partial int RegisterApplicationRestart(string line, uint flags);
    [LibraryImport("kernel32")] private static partial int UnregisterApplicationRestart();

    /// 命令行里带这个，是崩了以后自己开的。后面跟着上一份的编号。
    private const string Back = "--back";
    /// 刚打开就崩，再开还是崩，别没完没了。
    private static readonly TimeSpan Enough = TimeSpan.FromSeconds(60);

    /// 上一份还没退干净就等一等，不然会以为已经开着一份了。
    public static void Wait(string[] args)
    {
        if (Array.IndexOf(args, Back) is var at && (at < 0 || args.Length <= at + 1 || !int.TryParse(args[at + 1], out _))) return;
        try
        {
            using var old = Process.GetProcessById(int.Parse(args[at + 1]));
            if (!old.ProcessName.StartsWith("Notch", StringComparison.OrdinalIgnoreCase) || old.WaitForExit(5000)) return;
            old.Kill();
            old.WaitForExit(3000);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    public static void Watch()
    {
        var since = Stopwatch.StartNew();
        // 连我们自己都来不及管的那种崩，交给系统重新打开；关机重启、装更新的时候不用它管。
        const uint noPatch = 4, noReboot = 8;
        _ = RegisterApplicationRestart(Back, noPatch | noReboot);
        AppDomain.CurrentDomain.UnhandledException += (_, _) =>
        {
            if (since.Elapsed < Enough || Environment.ProcessPath is not { } me) return;
            _ = UnregisterApplicationRestart();
            try { Process.Start(new ProcessStartInfo(me) { UseShellExecute = false, ArgumentList = { Back, Environment.ProcessId.ToString() } })?.Dispose(); }
            catch (Exception e) { Console.Error.WriteLine($"没能重新打开：{e.GetType().Name}"); }
        };
    }
}
