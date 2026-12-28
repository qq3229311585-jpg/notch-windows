using Avalonia.Threading;

namespace Notch.Platform;

/// 只开一份：两份会一起弹提醒，也会抢同一个 Ctrl+L。
public static class WindowsOnce
{
    // 留着不放，软件关掉时系统会收走。
    private static EventWaitHandle? mine, quitting;

    /// 已经开着一份了就叫它一声，返回 false。
    public static bool Claim()
    {
        mine = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Notch.Open", out var isFirst);
        if (!isFirst) mine.Set();
        return isFirst;
    }

    private const string Quit = @"Local\Notch.Quit";

    /// 新版要来换掉我了，自己退出去。
    public static void OnQuit(Action run)
    {
        quitting = new EventWaitHandle(false, EventResetMode.AutoReset, Quit);
        ThreadPool.RegisterWaitForSingleObject(quitting, (_, _) => Dispatcher.UIThread.Post(run), null, Timeout.Infinite, true);
    }

    /// 请开着的那份退出。以前的版本听不懂，返回 false。
    public static bool AskToQuit()
    {
        if (!EventWaitHandle.TryOpenExisting(Quit, out var quit)) return false;
        using (quit) quit.Set();
        return true;
    }

    /// 又双击了一次图标。
    public static void OnAgain(Action run) =>
        ThreadPool.RegisterWaitForSingleObject(mine!, (_, _) => Dispatcher.UIThread.Post(run), null, Timeout.Infinite, false);
}
