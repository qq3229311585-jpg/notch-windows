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

    public static Control Listening(string? heard, out Wave wave)
    {
        wave = new Wave();
        return Look.Row(wave, Look.Text(heard ?? "在听", color: heard is null ? Look.Dim : null));
    }

    /// 今天还有什么，正在放什么。
    public static Control Today(IReadOnlyList<Reminder> pending, MediaSession? media, Action<MediaCommand> send)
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
        foreach (var r in pending.Take(4))
            stack.Children.Add(Look.Row(Look.Text(r.Due.LocalDateTime.ToString("HH:mm"), 13, color: Look.Dim), Look.Text(r.Title, 13.5)));
        if (pending.Count > 4) stack.Children.Add(Look.Text($"还有 {pending.Count - 4} 件", 12, color: Look.Dim));
        if (stack.Children.Count == 0) stack.Children.Add(Look.Text("今天没有安排", color: Look.Dim));
        return stack;
    }
}

/// 到点弹出的那一条：圆圈、名字、慢慢收完的线、推迟几分钟。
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

    public DuePage(Reminder reminder, DateTimeOffset now)
    {
        name = new StrikeText(reminder.Title);
        var late = (int)(now - reminder.Due).TotalMinutes;
        if (late >= 1) time.Text = late < 60 ? $"{late} 分钟前" : $"{late / 60} 小时前";
        Children.Add(Look.Row(tile, name, time));
        Fuse.Margin = new Thickness(53, 9, 0, 0);
        Children.Add(Fuse);
        if (!string.IsNullOrWhiteSpace(reminder.Note))
        {
            var note = Look.Text(reminder.Note.Trim(), 12.5, color: Look.Dim);
            note.MaxLines = 3;
            note.Margin = new Thickness(53, 9, 0, 0);
            Children.Add(note);
        }
        choices = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(46, 6, 0, -4) };
        foreach (var minutes in ReminderQueue.SnoozeMinutes)
            choices.Children.Add(Look.Link($"{minutes} 分钟", () => { if (!isOver) { End(); time.Text = $"{minutes} 分钟后"; Snoozed?.Invoke(minutes); } }));
        Children.Add(choices);
        tile.PointerReleased += (_, _) => Complete();
    }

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
