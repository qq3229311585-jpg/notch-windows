using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Notch.Platform;

/// 用 winmm 的 PlaySound 从内存里放。
public sealed partial class WindowsSpeaker : ISpeaker
{
    [LibraryImport("winmm", EntryPoint = "PlaySoundW")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PlaySound(nint sound, nint module, uint flags);

    /// 放的时候系统一直在读这块内存，所以钉住不动，软件开着就一直留着。
    private readonly Dictionary<(Chime, int), byte[]?> loaded = [];

    public void Play(Chime chime, int step = 0)
    {
        if (Load(chime, step) is not { } sound) return;
        const uint async = 1, noDefault = 2, memory = 4;
        PlaySound(Marshal.UnsafeAddrOfPinnedArrayElement(sound, 0), 0, async | noDefault | memory);
    }

    /// 读不到是 null，就不出声。
    internal byte[]? Load(Chime chime, int step = 0)
    {
        step = chime == Chime.Tick ? Math.Clamp(step, 0, 3) : 0;
        if (loaded.TryGetValue((chime, step), out var sound)) return sound;
        var found = chime switch
        {
            // 用什么、多大声，都跟 Mac 刘海（和 MacSpeaker）一样，不另外挑。
            // 公开的包不带苹果的声音，就用 Windows 自带的，水滴用自己合成的。
            Chime.Todo => Own("Glass.wav", 0.4) ?? FromSystem("Windows Notify Calendar.wav", "Windows Notify.wav"),
            Chime.Event => Own("Submarine.wav", 0.4) ?? FromSystem("Windows Notify System Generic.wav", "Windows Notify.wav"),
            Chime.Tick => Own($"SnoozeTick{step}.wav", 0.22),
            Chime.Set => Own("SnoozeSet.wav", 0.3),
            _ => Own("Droplet-EncoreInfinitum.wav", 0.6) ?? Own("Drop.wav", 0.6),
        };
        if (found is null) return loaded[(chime, step)] = null;
        var pinned = GC.AllocateArray<byte>(found.Length, pinned: true);
        found.CopyTo(pinned, 0);
        return loaded[(chime, step)] = pinned;
    }

    private static byte[]? FromSystem(params ReadOnlySpan<string> names)
    {
        foreach (var name in names)
            try { return File.ReadAllBytes(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media", name)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }

    /// PlaySound 不能调音量，所以先把波形本身调小。只认带在软件里的那几个 16 位的 wav。
    private static byte[]? Own(string name, double volume)
    {
        if (Sounds.Embedded(name) is not { } wav) return null;
        // 头 12 个字节以后是一段一段的：四个字母的名字、长度、内容。
        for (var at = 12; at + 8 <= wav.Length;)
        {
            var size = BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(at + 4));
            if (wav.AsSpan(at, 4).SequenceEqual("data"u8))
            {
                foreach (ref var sample in MemoryMarshal.Cast<byte, short>(wav.AsSpan(at + 8, size)))
                    sample = (short)(sample * volume);
                return wav;
            }
            at += 8 + size + (size & 1);
        }
        return null;
    }
}
