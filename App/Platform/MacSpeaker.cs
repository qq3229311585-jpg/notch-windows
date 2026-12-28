using System.Runtime.InteropServices;

namespace Notch.Platform;

/// 用系统的 NSSound 放。读过的一直留着，放的时候不用再读盘。
public sealed partial class MacSpeaker : ISpeaker
{
    private const string ObjC = "/usr/lib/libobjc.dylib";
    private const string Droplet = "/System/Library/PrivateFrameworks/ToneLibrary.framework/Versions/A/Resources/AlertTones/EncoreInfinitum/Droplet-EncoreInfinitum.caf";

    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)] private static partial nint sel_registerName(string name);
    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)] private static partial nint objc_getClass(string name);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial nint Send(nint o, nint selector);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial nint Send(nint o, nint selector, nint value);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial nint Send(nint o, nint selector, nint first, nint second);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint Send(nint o, nint selector, string value);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial void SendFloat(nint o, nint selector, float value);

    private readonly Dictionary<(Chime, int), nint> loaded = [];

    public void Play(Chime chime, int step = 0)
    {
        var sound = Load(chime, step);
        if (sound == 0) return;
        // 上一声没放完的话，不先停就不会重放。
        Send(sound, sel_registerName("stop"));
        Send(sound, sel_registerName("play"));
    }

    /// 读不到是 0，就不出声。
    internal nint Load(Chime chime, int step = 0)
    {
        step = chime == Chime.Tick ? Math.Clamp(step, 0, 3) : 0;
        if (loaded.TryGetValue((chime, step), out var sound)) return sound;
        var (found, volume) = chime switch
        {
            Chime.Todo => (Named("Glass"), 0.4f),
            Chime.Event => (Named("Submarine"), 0.4f),
            Chime.Tick => (Own($"SnoozeTick{step}.wav"), 0.22f),
            Chime.Set => (Own("SnoozeSet.wav"), 0.3f),
            _ => (FromFile(Droplet) is not 0 and var drop ? drop : Named("Bottle"), 0.6f),
        };
        if (found != 0) SendFloat(found, sel_registerName("setVolume:"), volume);
        return loaded[(chime, step)] = found;
    }

    private static nint Text(string value) => Send(objc_getClass("NSString"), sel_registerName("stringWithUTF8String:"), value);

    private static nint New() => Send(objc_getClass("NSSound"), sel_registerName("alloc"));

    // soundNamed 给的不归我们，要自己留住。
    private static nint Named(string name) =>
        Send(Send(objc_getClass("NSSound"), sel_registerName("soundNamed:"), Text(name)), sel_registerName("retain"));

    private static nint FromFile(string path) => Send(New(), sel_registerName("initWithContentsOfFile:byReference:"), Text(path), 0);

    private static unsafe nint Own(string name)
    {
        if (Sounds.Embedded(name) is not { } bytes) return 0;
        fixed (byte* start = bytes)
        {
            var data = Send(objc_getClass("NSData"), sel_registerName("dataWithBytes:length:"), (nint)start, bytes.Length);
            return Send(New(), sel_registerName("initWithData:"), data);
        }
    }
}
