using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Notch.Core;

namespace Notch;

/// 弹窗里每一步长什么样。
public static class Pages
{
    public static Control Message(string title, string? detail = null, params (string Text, Action Run)[] links)
    {
        var words = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(Look.Text(title, bold: true));
        if (detail is not null) words.Children.Add(Look.Text(detail, 12.5, color: Look.Dim));
        var side = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (text, run) in links) side.Children.Add(Look.Link(text, run));
        return Look.Row(null, words, side);
    }

    /// 在听、在想都只有动效，不打字，最后直接跳出卡片。
    public static Control Listening(out Voice voice, Motion motion = Motion.Dot) => voice = new Voice(motion);

    /// 记好了什么，几秒内能撤销。一次说了几件就一件一行，各撤各的。还缺的那句问在最下面。
    public static Control Saved(IReadOnlyList<Event> added, IReadOnlyList<Event> finished, string? question, DateTime now, Action<Event> undo)
    {
        var stack = new StackPanel { Spacing = 12 };
        void Add(Event e, string detail, bool isDone)
        {
            var words = new StackPanel { Spacing = 3, Children = { Look.Text(e.Title, bold: true), Look.Text(detail, 12.5, color: Look.Dim) } };
            stack.Children.Add(Look.Row(Sign(e.Kind, isDone), words, Look.Link("撤销", () => undo(e))));
        }
        foreach (var e in added)
        {
            var detail = $"{(e.Kind == Kind.Event ? "日程" : "提醒")} · {e.When(now)}";
            foreach (var more in new[] { e.Location, e.Note }) if (more is not null) detail += "\n" + more;
            Add(e, detail, false);
        }
        foreach (var e in finished) Add(e, "做完了", true);
        if (question is not null)
        {
            var ask = Look.Text(question, color: Look.Tint);
            ask.Margin = new Thickness(26, 0, 0, 0); // 跟上面的字对齐
            stack.Children.Add(ask);
        }
        return stack;
    }

    /// 跟到点弹窗一个意思：圆圈是提醒，能勾掉；竖杠是日程，到点就过去。
    private static Control Sign(Kind kind, bool isDone) => new Panel
    {
        Width = 16, Height = 34, VerticalAlignment = VerticalAlignment.Top,
        Children =
        {
            kind == Kind.Event && !isDone
                ? new Border { Width = 4, Height = 30, CornerRadius = new CornerRadius(2), Background = Look.Tint }
                : new Avalonia.Controls.Shapes.Ellipse { Width = 15, Height = 15, Stroke = Look.Tint, StrokeThickness = 2, Fill = isDone ? Look.Tint : null },
        },
    };

    /// 改和删先问一声，不点就不动。
    public static Control Confirm(IReadOnlyList<Change> changes, DateTime now, Action yes, Action no)
    {
        var stack = new StackPanel { Spacing = 9 };
        foreach (var (before, after) in changes)
        {
            var words = new StackPanel { Spacing = 3 };
            words.Children.Add(Look.Text(after is null ? $"取消「{before.Title}」？" : $"改成「{after.Title}」{Tell(after, now)}？", bold: true));
            words.Children.Add(Look.Text(after is null ? Tell(before, now) : $"原来是「{before.Title}」{Tell(before, now)}", 12.5, color: Look.Dim));
            stack.Children.Add(words);
        }
        stack.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(-7, 0, 0, -4),
            Children = { Look.Link(changes.All(c => c.After is null) ? "取消它" : "改", yes), Look.Link("不动", no) },
        });
        return stack;

        static string Tell(Event e, DateTime now) =>
            string.Join("，", new[] { (e.Kind == Kind.Event ? "日程 " : "提醒 ") + e.When(now), e.Location, e.Note }.Where(s => s is not null));
    }

    /// 今天还有什么，正在放什么。
    public static Control Today(IReadOnlyList<(string When, string Title)> pending, MediaSession? media, Action<MediaCommand> send)
    {
        var stack = new StackPanel { Spacing = 9 };
        if (media is not null)
        {
            var words = new StackPanel { Spacing = 2 };
            var title = Look.Text(media.Title, 13.5, true);
            title.MaxLines = 2;
            title.TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis;
            words.Children.Add(title);
            var from = media.Artist.Length > 0 ? $"{media.Artist} · {media.AppName}" : media.AppName;
            words.Children.Add(Look.Text((media.Kind == MediaKind.Music ? "音乐 · " : "视频 · ") + from, 12, color: Look.Dim));
            stack.Children.Add(Look.Row(null, words, Look.Link(media.IsPlaying ? "暂停" : "播放", () => send(MediaCommand.PlayPause))));
        }
        foreach (var (when, title) in pending.Take(4))
            stack.Children.Add(Look.Row(Look.Text(when, 13, color: Look.Dim), Look.Text(title, 13.5)));
        if (pending.Count > 4) stack.Children.Add(Look.Text($"还有 {pending.Count - 4} 件", 12, color: Look.Dim));
        if (stack.Children.Count == 0) stack.Children.Add(Look.Text("今天没有安排", color: Look.Dim));
        return stack;
    }
}

/// 到点弹出的那一条。提醒有圆圈，能勾掉、能推迟；日程是一道竖杠，看过就行，点一下收走。
public sealed class DuePage : StackPanel
{
    private readonly CheckTile tile = new();
    private readonly StrikeText name;
    private readonly TextBlock time = Look.Text("现在", 12, color: Look.Dim);
    private readonly StackPanel choices;
    private bool isOver;
    public FuseLine Fuse { get; } = new(ReminderQueue.Stay);
    public event Action? Completed;
    public event Action<int>? Snoozed;
    public event Action? Dismissed;

    public DuePage(Reminder reminder, DateTimeOffset now)
    {
        name = new StrikeText(reminder.Title);
        var isEvent = reminder.Kind == Kind.Event;
        // 还没到的往上取整，早到的几秒不算少一分钟。
        var late = (int)Math.Floor((now - reminder.Start).TotalMinutes);
        if (late != 0) time.Text = Span(Math.Abs(late)) + (late > 0 ? "前" : "后");
        var indent = isEvent ? 14 : 53;
        Children.Add(Look.Row(isEvent ? new Border { Width = 4, MinHeight = 30, CornerRadius = new CornerRadius(2), Background = Look.Tint } : tile, name, time));
        Fuse.Margin = new Thickness(indent, 9, 0, 0);
        Children.Add(Fuse);
        if (!string.IsNullOrWhiteSpace(reminder.Note))
        {
            var note = Look.Text(reminder.Note.Trim(), 12.5, color: Look.Dim);
            note.MaxLines = 3;
            note.Margin = new Thickness(indent, 9, 0, 0);
            Children.Add(note);
        }
        choices = new StackPanel();
        if (isEvent)
        {
            Background = Avalonia.Media.Brushes.Transparent;
            PointerReleased += (_, _) => { if (!isOver) { End(); Dismissed?.Invoke(); } };
            return;
        }
        choices = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(46, 6, 0, -4) };
        foreach (var minutes in ReminderQueue.SnoozeMinutes)
            choices.Children.Add(Look.Link($"{minutes} 分钟", () => { if (!isOver) { End(); time.Text = $"{minutes} 分钟后"; Snoozed?.Invoke(minutes); } }));
        Children.Add(choices);
        tile.PointerReleased += (_, _) => Complete();
    }

    private static string Span(int minutes) => minutes < 60 ? $"{minutes} 分钟" : $"{minutes / 60} 小时";

    public void Complete()
    {
        if (isOver) return;
        End();
        tile.Fill();
        name.Strike();
        Completed?.Invoke();
    }

    private void End()
    {
        isOver = true;
        Fuse.IsHeld = true;
        Fuse.Opacity = 0;
        choices.Opacity = 0.35;
    }
}
