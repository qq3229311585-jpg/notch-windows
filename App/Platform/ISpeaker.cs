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
