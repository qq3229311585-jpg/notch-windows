namespace Notch.Core;

/// 鼠标停多久打开、离开多久收。不碰界面、不看表，时间从外面给。
public sealed class Hover
{
    /// 药丸露着，停一下就开。
    public static readonly TimeSpan OnPill = TimeSpan.FromSeconds(0.3);
    /// 什么都没露时久一点，免得去点浏览器标签页时误开。
    public static readonly TimeSpan OnEdge = TimeSpan.FromSeconds(0.4);
    public static readonly TimeSpan Away = TimeSpan.FromSeconds(0.4);

    private DateTimeOffset? since, left;
    private bool isBlocked;

    /// 没开着时问：该打开了吗。
    public bool ShouldOpen(bool isPointed, bool hasPill, DateTimeOffset now)
    {
        left = null;
        if (!isPointed)
        {
            (since, isBlocked) = (null, false);
            return false;
        }
        since ??= now;
        return !isBlocked && now - since >= (hasPill ? OnPill : OnEdge);
    }

    /// 停出来的那张开着时问：该收了吗。
    public bool ShouldClose(bool isPointed, DateTimeOffset now)
    {
        since = null;
        left = isPointed ? null : left ?? now;
        return now - left >= Away;
    }

    /// 刚上滑收起、或者别的东西刚收走：鼠标要先离开一次才再打开。
    public void Block() => isBlocked = true;
}
