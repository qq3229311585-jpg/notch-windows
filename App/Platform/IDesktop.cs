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
    /// 能不能把窗口裁成一小块。能的话窗口一直一样大，只有里面的黑块在变：
    /// Windows 上改窗口的大小和位置是两步，居中的东西会歪一下、闪一下。
    bool CanTrim(Window window) => false;
    /// 只留这一块，按窗口里的像素算。外面的看不见，鼠标也点到后面的软件上。null 是整个窗口。
    void Trim(Window window, Avalonia.PixelRect? kept) { }
    /// 屏幕上这一点现在是不是黑的。看不到屏幕就是 null。
    bool? IsBlack(int x, int y) => null;
    /// 固定大小的窗口该在哪、多大。两块屏幕缩放不一样时，框架算的会是另一块屏幕的。
    void Hold(Window window, Avalonia.PixelRect to) { }
    /// 系统眼里这个窗口现在什么样，写进日志。
    string Describe(Window window) => "";
}
