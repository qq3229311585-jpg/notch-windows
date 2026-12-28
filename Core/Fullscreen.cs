namespace Notch.Core;

public readonly record struct Area(int Left, int Top, int Right, int Bottom)
{
    public bool Covers(Area other) => Left <= other.Left && Top <= other.Top && Right >= other.Right && Bottom >= other.Bottom;
}

/// 屏幕上的一个窗口。HasFrame 是有标题栏，IsZoomed 是点了最大化。
public readonly record struct Pane(Area Area, bool HasFrame, bool IsZoomed);

/// 这一个屏幕是不是正全屏放着东西。只看这个屏幕，别的屏幕全屏不关它的事。
public static class Fullscreen
{
    /// panes 从最上面的开始。第一个占满屏幕的说了算，被它盖住的不管。返回是第几个，没有全屏是 -1。
    public static int Find(Area screen, Area work, IReadOnlyList<Pane> panes)
    {
        for (var i = 0; i < panes.Count; i++)
        {
            var pane = panes[i];
            // 任务栏会自己藏起来的电脑上，普通的最大化窗口也有整个屏幕大。
            if (pane.Area.Covers(screen)) return pane.IsZoomed && pane.HasFrame ? -1 : i;
            if (pane.Area.Covers(work)) return -1;
        }
        return -1;
    }
}
