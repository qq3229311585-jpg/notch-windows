using System.Diagnostics;
using System.Security.Cryptography;
using Microsoft.Win32;
using Notch.Core;

namespace Notch.Platform;

/// 双击哪里下载来的都行：自己搬到固定的地方，把旧的换掉，再从那里打开。不用用户去退出、去盖文件。
public static class WindowsSetup
{
    private static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Notch");
    private static readonly string Target = Path.Combine(Home, "Notch.exe");

    /// 返回 true 就在这里接着开；false 是已经从固定的地方打开了，这一份可以退了。
    public static bool Settle(string[] args)
    {
        if (Environment.ProcessPath is not { } me || string.Equals(me, Target, StringComparison.OrdinalIgnoreCase)) return true;
        try
        {
            var others = Others();
            // 同一版也要看一眼：可能是专门把密钥放到旁边再来开的。
            Directory.CreateDirectory(Home);
            foreach (var folder in others.Select(o => Path.GetDirectoryName(o.Path)!).Concat(Before()).Prepend(Path.GetDirectoryName(me)!)) CarryKey(folder);
            // 同一版又双击了一次：固定的那份开着的话会自己跳出设置。
            var isSame = File.Exists(Target) && Same(me, Target);
            if (!isSame || others.Any(o => !string.Equals(o.Path, Target, StringComparison.OrdinalIgnoreCase)))
            {
                Stop(others);
                if (!isSame) Replace(me);
                Remember();
            }
            var start = new ProcessStartInfo(Target) { UseShellExecute = false, WorkingDirectory = Home };
            foreach (var arg in args) start.ArgumentList.Add(arg);
            start.ArgumentList.Add("--installed");
            using var opened = Process.Start(start);
            // 一开就出错退掉（比如被杀毒软件拦了），就在原地开。
            if (opened?.WaitForExit(2000) != true || opened.ExitCode == 0) return false;
            Console.Error.WriteLine($"装好的那份打不开（{opened.ExitCode}），在原地打开");
            return true;
        }
        catch (Exception e)
        {
            // 装不成也要能用，就在原地开。
            Console.Error.WriteLine($"没装成，在原地打开：{e.GetType().Name} {e.Message}");
            return true;
        }
    }

    /// 别的正开着的我们自己。
    private static List<(Process Process, string Path)> Others()
    {
        var found = new List<(Process, string)>();
        foreach (var process in Process.GetProcesses())
        {
            // 下载过几次的会叫 Notch (1)。
            if (process.Id != Environment.ProcessId && process.ProcessName.StartsWith("Notch", StringComparison.OrdinalIgnoreCase))
                try
                {
                    if (process.MainModule?.FileName is { } path && IsOurs(path)) { found.Add((process, path)); continue; }
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException) { }
            process.Dispose();
        }
        return found;
    }

    /// 有别的软件也叫 Notch，不能关错。打包时末尾有一张清单，里面有我们自己那个文件的名字。
    private static bool IsOurs(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var tail = new byte[Math.Min(file.Length, 64 * 1024)];
        file.Seek(-tail.Length, SeekOrigin.End);
        file.ReadExactly(tail);
        return tail.AsSpan().IndexOf("Notch.Core.dll"u8) >= 0;
    }

    private static void Stop(List<(Process Process, string Path)> others)
    {
        if (others.Count == 0) return;
        var isAsked = WindowsOnce.AskToQuit();
        foreach (var (process, _) in others)
        {
            if (isAsked && process.WaitForExit(3000)) continue;
            // 以前的版本不会自己退。记下的事都是当场存的，关掉不会丢。
            try { process.Kill(); } catch (InvalidOperationException) { }
            process.WaitForExit(5000);
        }
        Console.Error.WriteLine($"关掉了旧的 {others.Count} 份");
    }

    private static bool Same(string a, string b)
    {
        if (new FileInfo(a).Length != new FileInfo(b).Length) return false;
        using var first = File.OpenRead(a);
        using var second = new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return SHA256.HashData(first).AsSpan().SequenceEqual(SHA256.HashData(second));
    }

    private static void Replace(string me)
    {
        var part = Target + ".new";
        using (var from = File.OpenRead(me))
        using (var to = File.Create(part)) from.CopyTo(to);
        // 刚退出的那份，文件可能还被占着一会儿。
        for (var i = 0; ; i++)
            try { File.Move(part, Target, true); return; }
            catch (Exception e) when (i < 20 && e is IOException or UnauthorizedAccessException) { Thread.Sleep(250); }
    }

    /// 旧的没开着，开机自启里也还记着它在哪。
    private static IEnumerable<string> Before()
    {
        using var run = Registry.CurrentUser.OpenSubKey(WindowsDesktop.Run);
        return run?.GetValue("Notch") is string old && Path.GetDirectoryName(old.Trim('"')) is { Length: > 0 } folder ? [folder] : [];
    }

    /// 放在旁边的密钥一起搬过去；已经有了就不动。
    private static void CarryKey(string folder)
    {
        var (from, to) = (Path.Combine(folder, "key.txt"), Path.Combine(Home, "key.txt"));
        if (File.Exists(from) && !File.Exists(to)) File.Copy(from, to);
    }

    /// 开机自启指到新地方，开始菜单里放一个，关掉以后找得回来。
    private static void Remember()
    {
        try
        {
            using (var run = Registry.CurrentUser.OpenSubKey(WindowsDesktop.Run, true))
                if (run?.GetValue("Notch") is not null) run.SetValue("Notch", $"\"{Target}\"");
            if (Type.GetTypeFromProgID("WScript.Shell") is not { } type || Activator.CreateInstance(type) is not { } shell) return;
            dynamic link = ((dynamic)shell).CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Notch.lnk"));
            link.TargetPath = Target;
            link.WorkingDirectory = Home;
            link.Save();
        }
        catch (Exception e) { Console.Error.WriteLine($"开始菜单或自启没弄好：{e.GetType().Name}"); }
    }
}
