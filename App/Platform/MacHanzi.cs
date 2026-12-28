using System.Runtime.InteropServices;

namespace Notch.Platform;

/// 繁简互转，用系统自带的对照表。
public static unsafe partial class Hanzi
{
    private const string Foundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    [StructLayout(LayoutKind.Sequential)] private struct Range { public nint Start, Length; }
    [LibraryImport(Foundation)] private static partial nint CFStringCreateMutable(nint allocator, nint most);
    [LibraryImport(Foundation)] private static partial void CFStringAppendCharacters(nint text, char* characters, nint count);
    [LibraryImport(Foundation)] private static partial byte CFStringTransform(nint text, nint range, nint transform, byte isReversed);
    [LibraryImport(Foundation)] private static partial nint CFStringGetLength(nint text);
    [LibraryImport(Foundation)] private static partial void CFStringGetCharacters(nint text, Range range, char* buffer);
    [LibraryImport(Foundation)] private static partial void CFRelease(nint thing);

    public static string Simplify(string text) => Map(text, "Hant-Hans");
    public static string Traditional(string text) => Map(text, "Hans-Hant");

    private static nint Make(string text)
    {
        var made = CFStringCreateMutable(0, 0);
        fixed (char* c = text) CFStringAppendCharacters(made, c, text.Length);
        return made;
    }

    private static string Map(string text, string how)
    {
        var (made, transform) = (Make(text), Make(how));
        try
        {
            if (CFStringTransform(made, 0, transform, 0) == 0) return text;
            var result = new char[CFStringGetLength(made)];
            fixed (char* c = result) CFStringGetCharacters(made, new Range { Length = result.Length }, c);
            return new string(result);
        }
        finally { CFRelease(made); CFRelease(transform); }
    }
}
