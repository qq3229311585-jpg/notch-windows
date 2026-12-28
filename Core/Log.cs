namespace Notch.Core;

/// 出错记到一个文件里。Windows 上没有地方看得到打印出来的字。只记出了什么错，不记说的话和日程。
public static class Log
{
    public static readonly string File = Path.Combine(Store.Folder, "log.txt");
    private const long Longest = 256 * 1024;

    /// 从现在起，打印到错误里的都带上时间写进文件。写不了就算了，不耽误用。
    public static void Start(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var isLong = new FileInfo(path) is { Exists: true, Length: > Longest };
            var file = new FileStream(path, isLong ? FileMode.Create : FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            Console.SetError(TextWriter.Synchronized(new Stamped(file)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Console.Error.WriteLine($"崩了：{e.ExceptionObject}");
        TaskScheduler.UnobservedTaskException += (_, e) => Console.Error.WriteLine($"后台出错：{e.Exception}");
    }

    private sealed class Stamped(Stream file) : StreamWriter(file)
    {
        public override void WriteLine(string? value)
        {
            base.WriteLine($"{DateTime.Now:MM-dd HH:mm:ss} {value}");
            Flush();
        }
    }
}
