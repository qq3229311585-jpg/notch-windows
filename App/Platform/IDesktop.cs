using Avalonia.Controls;

namespace Notch.Platform;

/// 每个系统各写一份的那一点。
public interface IDesktop : IDisposable
{
    /// 鼠标位置，跟窗口位置用同一种单位。
    (double X, double Y) Cursor { get; }
    /// 多久没碰键盘鼠标。
    TimeSpan Idle { get; }
    bool IsFullscreen { get; }
    /// 屏幕最上面有多高会被真刘海挡住。Windows 是 0。
    double TopInset { get; }
    /// 说话的键，写给人看的。
    string TalkKey { get; }
    Microphone Microphone();
    event Action? TalkStarted;
    event Action? TalkEnded;
    event Action? TalkCancelled;
    /// 盖在最上面，又不抢正在打字的窗口。
    void Prepare(Window window);
}
