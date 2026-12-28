using Notch.Core;

namespace Notch.Platform;

/// 录音。声音只放在内存里，不存成文件。
public abstract class Microphone : IDisposable
{
    /// 松手后再多录一点，最后一个字才不会被切掉。
    private static readonly TimeSpan Tail = TimeSpan.FromMilliseconds(200);
    private readonly Lock gate = new();
    private MemoryStream data = new();
    // 开和关都要花点时间，排着队在后台做，不卡界面。
    private Task work = Task.CompletedTask;

    /// 现在的音量，0 到 1。
    public double Level { get; private set; }
    /// 第一段声音已经进来了，可以开口了。
    public bool IsLive { get; private set; }

    public Task StartAsync()
    {
        lock (gate) { data = new(); Level = 0; IsLive = false; }
        return work = Then(work, Open);
    }

    public async Task<byte[]> StopAsync()
    {
        await Task.Delay(Tail);
        await (work = Then(work, Shut));
        lock (gate) { Level = 0; IsLive = false; return data.ToArray(); }
    }

    private static async Task Then(Task before, Action next)
    {
        try { await before.ConfigureAwait(false); } catch (IOException) { } // 上一次没开成，不影响这一次
        await Task.Run(next).ConfigureAwait(false);
    }

    protected void Take(ReadOnlySpan<byte> pcm)
    {
        if (pcm.IsEmpty) return;
        lock (gate) { data.Write(pcm); Level = Sound.Level(pcm); IsLive = true; }
    }

    /// 开不了就抛 IOException。
    protected abstract void Open();
    protected abstract void Shut();
    public virtual void Dispose() => Shut();
}

/// 拿现成的录音当麦克风，自己试的时候用。
public sealed class FakeMicrophone(IEnumerable<string> files) : Microphone
{
    private readonly Queue<string> files = new(files);
    protected override void Open() { if (files.TryDequeue(out var f)) Take(File.ReadAllBytes(f).AsSpan(44)); }
    protected override void Shut() { }
}
