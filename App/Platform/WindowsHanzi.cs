using System.Runtime.InteropServices;

namespace Notch.Platform;

/// 繁简互转，用系统自带的对照表。
public static unsafe partial class Hanzi
{
    [LibraryImport("kernel32", EntryPoint = "LCMapStringEx", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int LCMapStringEx(string locale, uint flags, char* source, int length, char* target, int room, nint version, nint reserved, nint handle);

    public static string Simplify(string text) => Map(text, 0x02000000);
    public static string Traditional(string text) => Map(text, 0x04000000);

    private static string Map(string text, uint flags)
    {
        if (text.Length == 0) return text;
        // 一个字对一个字，长度不变。
        var result = new char[text.Length];
        fixed (char* source = text, target = result)
        {
            var count = LCMapStringEx("zh-CN", flags, source, text.Length, target, result.Length, 0, 0, 0);
            return count > 0 ? new string(result, 0, count) : text;
        }
    }
}
