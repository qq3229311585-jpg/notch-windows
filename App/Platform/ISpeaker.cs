namespace Notch.Platform;

public enum Chime { Todo, Event, Tick, Set, Done }

public interface ISpeaker
{
    /// step 只有 Tick 用：第几格，越往后音越高。不会等声音放完。
    void Play(Chime chime, int step = 0);
}

public sealed class Mute : ISpeaker
{
    public void Play(Chime chime, int step = 0) { }
}

/// 带在软件里的那几个声音。
public static class Sounds
{
    public static byte[]? Embedded(string name)
    {
        using var stream = typeof(Sounds).Assembly.GetManifestResourceStream(name);
        if (stream is null) return null;
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        return data;
    }
}
