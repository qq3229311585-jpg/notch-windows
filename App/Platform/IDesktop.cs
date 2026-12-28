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
    /// 真刘海有多大。没有真刘海就是 0，弹窗从屏幕上边滑下来；有就从刘海里长出来。
    Avalonia.Size Notch { get; }
    /// 说话的键，写给人看的。
    string TalkKey { get; }
    Microphone Microphone();
    ISpeaker Speaker { get; }
    /// 开机自动打开。null 是这个系统上不提供。
    bool? StartsWithSystem { get; set; }
    /// 开着一个真窗口：要能切换过去，也要跑到别的软件前面。
    bool HasWindow { set; }
    /// 正收到的这一下滑动，是手指还是惯性。
    Core.Touch Touch { get; }
    /// 手指离开触摸板的那一刻。系统不说的就从不触发。
    event Action? TouchEnded;
    /// 弹窗的上边在屏幕多高的地方。Windows 就是最顶上；Mac 上试的时候要让开菜单栏。
    double Top { get; }
    /// 正等用户点头：这时按回车就是同意，Esc 就是不要。不等的时候绝不碰这两个键。
    bool WaitsForAnswer { set; }
    /// 同意是 true，不要是 false。
    event Action<bool>? Answered;
    event Action? TalkStarted;
    event Action? TalkEnded;
    event Action? TalkCancelled;
    /// 盖在最上面，又不抢正在打字的窗口。
    void Prepare(Window window);
}
