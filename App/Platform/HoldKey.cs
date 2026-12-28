using Avalonia.Threading;

namespace Notch.Platform;

/// 单独按住一个键说话。碰一下不算；跟别的键一起按，是在用快捷键，也不算。
public sealed class HoldKey
{
    private readonly DispatcherTimer holding = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private bool isTalking;
    public bool IsDown { get; private set; }
    public event Action? Started;
    public event Action? Ended;
    public event Action? Cancelled;

    public HoldKey() => holding.Tick += (_, _) =>
    {
        holding.Stop();
        isTalking = true;
        Started?.Invoke();
    };

    public void Set(bool down)
    {
        if (down == IsDown) return; // 按住时系统会一直重复报
        IsDown = down;
        if (down) holding.Start();
        else Finish(Ended);
    }

    /// 按着的时候又按了别的键。说话时按 Esc 也走这里。
    public void Interrupt()
    {
        if (IsDown) Finish(Cancelled);
    }

    private void Finish(Action? tell)
    {
        holding.Stop();
        if (!isTalking) return;
        isTalking = false;
        tell?.Invoke();
    }
}
