using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Notch.Core;

namespace Notch;

/// 能往下滑换成别的页面。
public interface IPullable
{
    void Pull();
}

/// 放着东西时鼠标停上去：封面、进度、三个按钮，下面一行是下一件要做的事。
public sealed class PlayerPage : StackPanel, IPullable, IHasCover
{
    private static readonly IBrush Over = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255));

    private readonly Agenda agenda;
    private readonly Func<DateTime> clock;
    private readonly Action<MediaCommand> send;
    private readonly Action<TimeSpan> seek;
    private readonly EventRows lines;
    private readonly Border art = new() { Width = 56, Height = 56, CornerRadius = new CornerRadius(12), ClipToBounds = true };
    private readonly RollText title = new(16, true), artist = new();
    private readonly Scrubber scrubber = new();
    private readonly StackPanel buttons = new() { Orientation = Orientation.Horizontal, Spacing = 18, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Panel next = new() { Margin = new Thickness(0, 20, 0, -8) };
    private MediaSession media;
    private byte[]? cover;
    private Avalonia.Media.Imaging.Bitmap? picture;
    private object? shownButtons;
    private EventEntry? shownNext;
    private bool hasNext;

    /// 点了下面那行，或者往下滑：换成整个清单。
    public event Action? ListWanted;

    public bool IsDragging => scrubber.IsDragging;
    public Border? Cover => art;
    private bool wasDragging;

    public PlayerPage(Agenda agenda, Func<DateTime> clock, MediaSession media, Func<Event, DateTime, Action?> finish,
        Action<MediaCommand> send, Action<TimeSpan> seek)
    {
        (this.agenda, this.clock, this.media, this.send, this.seek) = (agenda, clock, media, send, seek);
        lines = new EventRows(clock, finish, _ => { shownNext = null; hasNext = false; Update(); });
        var words = new StackPanel { Spacing = 5, VerticalAlignment = VerticalAlignment.Center, Children = { title, artist } };
        Children.Add(Look.Row(art, words));
        scrubber.Margin = new Thickness(0, 14, 0, 0);
        scrubber.Sought += to =>
        {
            this.media = this.media with { Position = to, At = DateTimeOffset.Now };
            scrubber.Session = this.media;
            seek(to);
        };
        scrubber.Dragged += ShowWords;
        Children.Add(scrubber);
        buttons.Margin = new Thickness(0, 10, 0, 0);
        Children.Add(buttons);
        Children.Add(next);
        Show();
        Update();
    }

    public void Pull() => ListWanted?.Invoke();

    /// 歌停了、软件关了都留着原来的，直到鼠标离开。
    public MediaSession? Media
    {
        set
        {
            if (value is null) return;
            media = value;
            Show();
        }
    }

    private void Show()
    {
        var isSameCover = (media.Cover ?? []).AsSpan().SequenceEqual(cover ?? []);
        if (!isSameCover || art.Background is null)
        {
            cover = media.Cover;
            picture?.Dispose();
            picture = cover is null ? null : new Avalonia.Media.Imaging.Bitmap(new MemoryStream(cover));
            art.Background = picture is null ? Look.Glass : new ImageBrush(picture) { Stretch = Stretch.UniformToFill };
            art.Child = picture is null ? Look.Picture(media.Kind == MediaKind.Music ? Icon.Note : Icon.Play, Look.Dim) : null;
        }
        title.Set(media.Title);
        scrubber.Session = media;
        scrubber.IsVisible = media.Duration > TimeSpan.Zero;
        ShowWords();

        var wanted = (object)(media.Kind, media.IsPlaying, media.CanSeek, media.CanNext, media.CanPrevious);
        if (Equals(wanted, shownButtons)) return;
        shownButtons = wanted;
        buttons.Children.Clear();
        var play = Button(media.IsPlaying ? Icon.Pause : Icon.Play, media.IsPlaying ? "暂停" : "播放", () => send(MediaCommand.PlayPause));
        if (media.Kind == MediaKind.Music)
            buttons.Children.AddRange([
                Button(Icon.Previous, "上一首", () => send(MediaCommand.Previous), media.CanPrevious), play,
                Button(Icon.Next, "下一首", () => send(MediaCommand.Next), media.CanNext),
            ]);
        else if (media.CanSeek)
            buttons.Children.AddRange([Button(Icon.Back, "退 10 秒", () => Skip(-10)), play, Button(Icon.Forward, "进 10 秒", () => Skip(10))]);
        else buttons.Children.Add(play);
    }

    private void Skip(int seconds)
    {
        var to = media.Now(DateTimeOffset.Now) + TimeSpan.FromSeconds(seconds);
        if (to < TimeSpan.Zero) to = TimeSpan.Zero;
        if (media.Duration > TimeSpan.Zero && to > media.Duration) to = media.Duration;
        media = media with { Position = to, At = DateTimeOffset.Now };
        scrubber.Session = media;
        seek(to);
    }

    /// 拖着的时候歌手那行写时间。
    private void ShowWords()
    {
        var text = scrubber.IsDragging ? $"{Time(scrubber.Where)} / {Time(media.Duration)}"
            : media.Artist.Length > 0 ? media.Artist : media.AppName;
        // 开始拖、松手时滚一下；拖着的时候数字直接跳。
        artist.Set(text, roll: !(scrubber.IsDragging && wasDragging));
        wasDragging = scrubber.IsDragging;
    }

    private static string Time(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t:mm\\:ss}" : $"{(int)t.TotalMinutes}:{t:ss}";

    /// 图标 24，点的范围 40，鼠标停上去垫一块圆。
    private static Control Button(Icon icon, string name, Action action, bool isEnabled = true)
    {
        var drawing = (Avalonia.Controls.Shapes.Path)Look.Picture(icon, Look.White);
        var picture = new Viewbox { Width = 24, Height = 24, Child = drawing };
        var button = new Border
        {
            Width = 40, Height = 40, CornerRadius = new CornerRadius(20), Background = Brushes.Transparent, Child = picture,
            Opacity = isEnabled ? 1 : 0.3,
        };
        Avalonia.Automation.AutomationProperties.SetName(button, name);
        if (!isEnabled) return button;
        button.Cursor = new Cursor(StandardCursorType.Hand);
        button.PointerEntered += (_, _) => button.Background = Over;
        button.PointerExited += (_, _) => button.Background = Brushes.Transparent;
        button.PointerReleased += (_, e) => { e.Handled = true; action(); };
        return button;
    }

    /// 事情或者时间变了。下一件没换就不动那一行。
    public void Update()
    {
        var now = clock();
        var today = agenda.Day(now.Date, now);
        // 先看接下来的，都过了再看到点没做的提醒。刚勾掉的那行等它自己收走。
        var found = today.FirstOrDefault(x => x.At >= now);
        if (found.Event is null) found = today.LastOrDefault(x => x.Event.Kind == Kind.Todo);
        var item = lines.Completing.Count > 0 ? shownNext?.Item
            : found.Event is null ? null : new EventItem(found.Event, found.At, found.At.Date == now.Date ? $"{found.At:HH:mm}" : "之前的", false);
        var entry = item is null ? null : new EventEntry(item, false, false);
        if (hasNext && entry == shownNext) return;
        (hasNext, shownNext) = (true, entry);
        next.Children.Clear();
        Control line;
        if (entry is null)
        {
            line = Look.One("今天没别的事");
            line.Height = 36;
        }
        else line = lines.Build(entry);
        line.VerticalAlignment = VerticalAlignment.Top;
        var target = new Border { Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand), Child = line };
        target.PointerReleased += (_, e) => { e.Handled = true; ListWanted?.Invoke(); };
        next.Children.Add(target);
    }

    /// 进度条：鼠标停上去变粗、露出圆点，能点能拖。软件不让跳就只是看看。
    private sealed class Scrubber : Control
    {
        private static readonly IBrush Track = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255));
        private readonly DispatcherTimer second = new() { Interval = TimeSpan.FromSeconds(1) };
        private MediaSession? session;
        private bool isOver, isAttached;
        private double part;

        public event Action<TimeSpan>? Sought;
        public event Action? Dragged;
        public bool IsDragging { get; private set; }
        public TimeSpan Where => (session?.Duration ?? default) * part;

        public Scrubber()
        {
            Height = 16;
            second.Tick += (_, _) => InvalidateVisual();
        }

        private bool CanSeek => session is { CanSeek: true };

        public MediaSession Session
        {
            set
            {
                // 拖着的时候换了歌，这次拖的不算了。
                if (IsDragging && session?.Title != value.Title) IsDragging = false;
                session = value;
                Cursor = CanSeek ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
                Run();
                InvalidateVisual();
            }
        }

        private void Run()
        {
            if (isAttached && session is { IsPlaying: true, Duration.Ticks: > 0 }) second.Start();
            else second.Stop();
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            isAttached = true;
            Run();
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            isAttached = false;
            Run();
            base.OnDetachedFromVisualTree(e);
        }

        protected override void OnPointerEntered(PointerEventArgs e) { base.OnPointerEntered(e); isOver = true; InvalidateVisual(); }
        protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); isOver = false; InvalidateVisual(); }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            if (!CanSeek) return;
            IsDragging = true;
            Move(e);
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (IsDragging) Move(e);
        }

        private void Move(PointerEventArgs e)
        {
            part = Math.Clamp(e.GetPosition(this).X / Bounds.Width, 0, 1);
            Dragged?.Invoke();
            InvalidateVisual();
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (!IsDragging) return;
            e.Handled = true;
            IsDragging = false;
            Sought?.Invoke(Where);
            Dragged?.Invoke();
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            base.OnPointerCaptureLost(e);
            if (!IsDragging) return;
            IsDragging = false;
            Dragged?.Invoke();
            InvalidateVisual();
        }

        public override void Render(DrawingContext c)
        {
            c.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
            if (session is not { Duration.Ticks: > 0 } s) return;
            var at = IsDragging ? part : s.Now(DateTimeOffset.Now) / s.Duration;
            var isBig = CanSeek && (isOver || IsDragging);
            var height = isBig ? 6 : 4;
            var (y, x) = (Bounds.Height / 2, Bounds.Width * Math.Clamp(at, 0, 1));
            c.DrawRectangle(Track, null, new Rect(0, y - height / 2.0, Bounds.Width, height), height / 2.0, height / 2.0);
            if (x > 0.5) c.DrawRectangle(Look.Tint, null, new Rect(0, y - height / 2.0, Math.Max(x, height), height), height / 2.0, height / 2.0);
            if (isBig) c.DrawEllipse(Look.Tint, null, new Point(x, y), 6, 6);
        }
    }
}
