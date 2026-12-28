namespace Notch.Core;

/// 出错记到一个文件里。Windows 上没有地方看得到打印出来的字。只记出了什么错、窗口怎么动，不记说的话、日程和歌名。
public static class Log
{
    public static readonly string File = Path.Combine(Store.Folder, "log.txt");
    private const long Longest = 2 * 1024 * 1024;

    /// 测试版才记得细。
    public static bool IsDetailed { get; set; }

    public static void Note(string what)
    {
        if (IsDetailed) Console.Error.WriteLine(what);
    }

    /// 从现在起，打印到错误里的都带上时间写进文件。写不了就算了，不耽误用。
    public static void Start(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // 太长了就换一份新的，上一份留着。
            if (new FileInfo(path) is { Exists: true, Length: > Longest }) System.IO.File.Move(path, path + ".old", true);
            var file = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            Console.SetError(TextWriter.Synchronized(new Stamped(file)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Console.Error.WriteLine($"崩了：{e.ExceptionObject}");
        TaskScheduler.UnobservedTaskException += (_, e) => Console.Error.WriteLine($"后台出错：{e.Exception}");
    }

    /// 按 args 说的取一段，写到 log-out.txt，返回里面写了什么。软件开着也能取。
    public static string Extract(IReadOnlyList<string> args)
    {
        string text;
        try
        {
            var lines = new List<string>();
            foreach (var path in new[] { File + ".old", File })
            {
                if (!System.IO.File.Exists(path)) continue;
                using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
                while (reader.ReadLine() is { } line) lines.Add(line);
            }
            var picked = LogQuery.Parse(args, DateTime.Now).Pick(lines).ToList();
            text = picked.Count > 0 ? string.Join(Environment.NewLine, picked) : $"这一段没有日志。整份有 {lines.Count} 行。";
        }
        catch (FormatException e) { text = e.Message + Environment.NewLine + LogQuery.Help; }
        Directory.CreateDirectory(Path.GetDirectoryName(File)!);
        // 带上标记，记事本和 PowerShell 才不会读成乱码。
        System.IO.File.WriteAllText(Path.Combine(Path.GetDirectoryName(File)!, "log-out.txt"), text + Environment.NewLine, new System.Text.UTF8Encoding(true));
        return text;
    }

    private sealed class Stamped(Stream file) : StreamWriter(file)
    {
        public override void WriteLine(string? value)
        {
            base.WriteLine($"{LogQuery.Stamp(DateTime.Now)} {value}");
            Flush();
        }
    }
}
