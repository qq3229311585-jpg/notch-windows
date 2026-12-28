using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Notch.Core;

namespace Notch;

/// 弹窗里每一步长什么样。
public static class Pages
{
    private const double Big = 16, Small = 14;

    public static Control Message(string title, string? detail = null, Control? side = null) => Look.Row(null, Words(title, detail), side);

    private static StackPanel Words(string title, params string?[] details)
    {
        var words = new StackPanel { Spacing = 5, VerticalAlignment = VerticalAlignment.Center, Children = { Look.Text(title, Big, true) } };
        foreach (var detail in details) if (!string.IsNullOrWhiteSpace(detail)) words.Children.Add(Look.Text(detail, Small, color: Look.Dim));
        return words;
    }

    /// 在听、在想都只有动效，不打字，最后直接跳出卡片。
    public static Control Listening(out Voice voice, Motion motion = Motion.Dot) => voice = new Voice(motion);

    /// 记好了什么，几秒内能撤销。一次说了几件就一件两行，各撤各的。还缺的那句问在最下面。
    public static Control Saved(IReadOnlyList<Event> added, IReadOnlyList<Event> finished, string? question, DateTime now, Action<Event> undo)
    {
        var stack = new StackPanel { Spacing = 18 };
        foreach (var e in added.Concat(finished))
        {
            var isDone = finished.Contains(e);
            var detail = isDone ? "做完了" : string.IsNullOrWhiteSpace(e.Location) ? e.Brief(now) : $"{e.Brief(now)} · {e.Location.Trim()}";
            var words = new StackPanel
            {
                Spacing = 5, VerticalAlignment = VerticalAlignment.Center,
                Children = { Look.One(e.Title, Big, true), Look.One(detail) },
            };
            stack.Children.Add(Look.Row(Sign(e.Kind, isDone), words, Look.Button(Icon.Undo, "撤销", () => undo(e))));
        }
        if (question is not null)
        {
            var ask = Look.Text(question, color: Look.Tint);
            ask.Margin = new Thickness(30, 0, 0, 0); // 跟上面的字对齐
            stack.Children.Add(ask);
        }
        return stack;
    }

    /// 跟到点弹窗一个意思：圆圈是提醒，能勾掉；竖杠是日程，到点就过去。
    private static Control Sign(Kind kind, bool isDone) => new Panel
    {
        Width = 16, Height = 22, VerticalAlignment = VerticalAlignment.Top,
        Children =
        {
            kind == Kind.Event && !isDone
                ? new Border { Width = 4, Height = 20, CornerRadius = new CornerRadius(2), Background = Look.Tint }
                : new Avalonia.Controls.Shapes.Ellipse { Width = 15, Height = 15, Stroke = Look.Tint, StrokeThickness = 2, Fill = isDone ? Look.Tint : null },
        },
    };
}

/// 改和删先问一声。回车或点亮着的那个就是同意；点叉、按 Esc、往上滑，或者等线走完，都是不动。
public sealed class ConfirmPage : StackPanel
{
    private bool isOver;
    public FuseLine Fuse { get; } = new(TimeSpan.FromSeconds(15));
    public event Action<bool>? Answered;

    public ConfirmPage(IReadOnlyList<Change> changes, DateTime now)
    {
        var rows = new StackPanel { Spacing = 16, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (before, after) in changes)
        {
            var words = new StackPanel { Spacing = 6 };
            if (after is null)
            {
                words.Children.Add(Look.Text($"取消「{before.Title}」？", 16, true));
                words.Children.Add(Look.Text(before.When(now), 14, color: Look.Dim));
            }
            else
            {
                words.Children.Add(before.Title == after.Title ? Look.Text(after.Title, 16, true) : Turn(before.Title, after.Title, 16));
                if (before.Kind != after.Kind) words.Children.Add(Turn(Called(before.Kind), Called(after.Kind), 14));
                var (was, will) = (before.When(now), after.When(now));
                // 同一天只写新的钟点，一眼看出改了多少。
                if (was != will) words.Children.Add(Turn(was, before.Start.Date == after.Start.Date && will.StartsWith(was.Split(' ')[0], StringComparison.Ordinal)
                    ? will[(will.IndexOf($"{after.Start:HH:mm}", StringComparison.Ordinal))..] : will, 14));
                if (before.Location != after.Location) words.Children.Add(Turn(before.Location, after.Location, 14));
                if (before.Note != after.Note) words.Children.Add(Turn(before.Note, after.Note, 14));
            }
            rows.Children.Add(words);
        }
        Children.Add(Look.Row(null, rows, new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center,
            Children = { Look.Button(Icon.Cross, "不动", () => Answer(false)), Look.Button(Icon.Enter, "同意，也可以按回车", () => Answer(true), main: true) },
        }));
        Fuse.Margin = new Thickness(0, 16, 0, 0);
        Fuse.Finished += () => Answer(false);
        Children.Add(Fuse);
    }

    private static string Called(Kind kind) => kind == Kind.Event ? "日程" : "提醒";

    /// 旧的划掉，箭头，新的亮着。
    private static WrapPanel Turn(string? was, string? will, double size)
    {
        var line = new WrapPanel();
        if (!string.IsNullOrEmpty(was))
        {
            var old = Look.Text(was, size, color: Look.Dim);
            old.TextDecorations = Avalonia.Media.TextDecorations.Strikethrough;
            line.Children.Add(old);
            var arrow = Look.Text("→", size, color: Look.Dim);
            arrow.Margin = new Thickness(8, 0);
            line.Children.Add(arrow);
        }
        line.Children.Add(Look.Text(will ?? "", size, true, Look.Tint));
        return line;
    }

    public void Answer(bool yes)
    {
        if (isOver) return;
        isOver = true;
        Fuse.IsHeld = true;
        Answered?.Invoke(yes);
    }
}

/// 到点弹出的那一条。提醒有圆圈，能勾掉、能推迟；日程是一道竖杠，看过就行，点一下收走。
public sealed class DuePage : StackPanel, ITurnable
{
    private readonly CheckTile tile = new();
    private readonly StrikeText name;
    private readonly TextBlock time;
    private readonly Ruler? ruler;
    private readonly DispatcherTimer hover = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private bool isPointed, isOver;
    public FuseLine Fuse { get; }
    public event Action? Completed;
    public event Action<int>? Snoozed;
    public event Action? Dismissed;
    /// 刻度上跳了一格。
    public event Action<int>? Ticked;

    public DuePage(Reminder reminder, DateTimeOffset now)
    {
        name = new StrikeText(reminder.Title);
        var isEvent = reminder.Kind == Kind.Event;
        // 还没到的往上取整，早到的几秒不算少一分钟。
        var late = (int)Math.Floor((now - reminder.Start).TotalMinutes);
        // 右边写这会儿几点。推迟过、晚弹了的提醒都不提晚了多久，日程才说开始多久了。
        time = Look.One($"{now:HH:mm}");
        if (late < 0 || (late > 0 && isEvent)) time.Text = Span(Math.Abs(late)) + (late > 0 ? "前" : "后");
        var indent = isEvent ? 18 : 57;
        Children.Add(Look.Row(isEvent ? new Border { Width = 4, MinHeight = 30, CornerRadius = new CornerRadius(2), Background = Look.Tint } : tile, name, time));
        Fuse = isEvent ? new FuseLine(ReminderQueue.Stay) : ruler = new Ruler();
        Fuse.Margin = new Thickness(indent, 12, 0, 0);
        Children.Add(Fuse);
        if (!string.IsNullOrWhiteSpace(reminder.Note))
        {
            var note = Look.Text(reminder.Note.Trim(), 14, color: Look.Dim);
            note.MaxLines = 2;
            note.TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis;
            note.Margin = new Thickness(indent, 12, 0, 0);
            Children.Add(note);
        }
        if (ruler is null)
        {
            Background = Avalonia.Media.Brushes.Transparent;
            PointerReleased += (_, _) => { if (!isOver) { End(); Dismissed?.Invoke(); } };
            return;
        }
        tile.PointerReleased += (_, _) => Complete();
        hover.Tick += (_, _) => { hover.Stop(); if (!isOver) ruler.IsRuler = true; };
        var (rest, color) = (time.Text, time.Foreground);
        ruler.Stepped += index =>
        {
            time.Text = index == 0 ? rest : $"{ReminderQueue.SnoozeMinutes[index - 1]} 分钟后";
            time.Foreground = index == 0 ? color : Look.Tint;
            Ticked?.Invoke(index);
        };
        ruler.Chosen += index => Dispatcher.UIThread.Post(() =>
        {
            if (isOver) return;
            if (index == 0) { if (!isPointed) ruler.IsRuler = false; return; }
            isOver = true;
            Fuse.IsHeld = true;
            Snoozed?.Invoke(ReminderQueue.SnoozeMinutes[index - 1]);
        });
    }

    /// 鼠标在不在弹窗上。进来停一下，线变成刻度。
    public bool IsPointed
    {
        set
        {
            if (isPointed == value || ruler is null) return;
            isPointed = value;
            if (value) hover.Start();
            else
            {
                hover.Stop();
                if (!ruler.IsPending && !isOver) ruler.IsRuler = false;
            }
        }
    }

    public int Rightward => 1;

    public bool Turn(double delta, TimeSpan at, Touch touch)
    {
        if (ruler is null) return false;
        if (isOver) return true;
        hover.Stop();
        ruler.IsRuler = true;
        ruler.Turn(delta);
        return true;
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
        hover.Stop();
        Fuse.IsHeld = true;
        Fuse.Opacity = 0;
    }
}
