using Notch.Core;

namespace Notch.Tests;

public class LogTests
{
    [Fact]
    public void 出的错带着时间写进文件()
    {
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName(), "log.txt");
        var before = Console.Error;
        try
        {
            Log.Start(path);
            Console.Error.WriteLine("麦克风打不开（2）");
        }
        finally { Console.SetError(before); }
        using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        Assert.EndsWith(" 麦克风打不开（2）", reader.ReadToEnd().TrimEnd());
    }
}
