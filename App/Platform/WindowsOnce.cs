using Avalonia.Threading;

namespace Notch.Platform;

/// 只开一份：两份会一起弹提醒，也会抢同一个 Ctrl+L。
public static class WindowsOnce
{
    // 留着不放，软件关掉时系统会收走。
    private static EventWaitHandle? mine;

    /// 已经开着一份了就叫它一声，返回 false。
    public static bool Claim()
    {
        mine = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Notch.Open", out var isFirst);
        if (!isFirst) mine.Set();
        return isFirst;
    }

    /// 又双击了一次图标。
    public static void OnAgain(Action run) =>
        ThreadPool.RegisterWaitForSingleObject(mine!, (_, _) => Dispatcher.UIThread.Post(run), null, Timeout.Infinite, false);
}
