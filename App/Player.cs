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

/// 放着东西时鼠标停上去：左边大封面，右边歌名、歌手、进度、三个按钮。
public sealed class PlayerPage : Panel, IPullable, IHasCover, IWide
{
    private static readonly IBrush Over = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255));
    private static readonly IBrush Gray = new SolidColorBrush(Color.FromRgb(142, 142, 147));
    private const double ArtSide = 132, Edge = 24, Left = 178, Right = 26, Top = 22;

    private readonly Action<MediaCommand> send;
    private readonly Action<TimeSpan> seek;
    private readonly Border art = new()
    {
        Width = ArtSide, Height = ArtSide, CornerRadius = new CornerRadius(13), ClipToBounds = true,
        Margin = new Thickness(Edge, Edge, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
    };
    private readonly StackPanel column = new();
    private readonly SongHead head;
    private readonly Scrubber scrubber = new();
    private readonly TextBlock passed = Time(), total = Time(), room = Time();
    private readonly Grid progress = new() { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 10, Margin = new Thickness(0, 15, 0, 0) };
    // 图形之间隔 40，点的范围各有 44，上下左右多出来的要扣掉。
    private readonly StackPanel buttons = new()
    {
        Orientation = Orientation.Horizontal, Spacing = 20, Margin = new Thickness(0, 5, 0, 0), HorizontalAlignment = HorizontalAlignment.Center,
    };
    private MediaSession media;
    private byte[]? cover;
    private Avalonia.Media.Imaging.Bitmap? picture;
    private object? shownButtons;

    /// 往下滑：换成整个清单。
    public event Action? ListWanted;

    public Size Card => new(640, 180);
    public bool IsDragging => scrubber.IsDragging;
    public Border? Cover => art;

    public PlayerPage(MediaSession media, Action<MediaCommand> send, Action<TimeSpan> seek)
    {
        (this.media, this.send, this.seek) = (media, send, seek);
        (Width, Height) = (Card.Width, Card.Height);
        head = new SongHead(Card.Width - Left - Right, () => scrubber.Where);
        // 左边的时间叠在一个看不见的总时长上，走到两位数时进度条不跳。
        room.Opacity = 0;
        var left = new Panel { Children = { room, passed } };
        Grid.SetColumn(scrubber, 1);
        Grid.SetColumn(total, 2);
        progress.Children.AddRange([left, scrubber, total]);
        scrubber.Sought += to =>
        {
            this.media = this.media with { Position = to, At = DateTimeOffset.Now };
            scrubber.Session = this.media;
            seek(to);
        };
        scrubber.Moved += () => passed.Text = Format(scrubber.Where);
        column.Children.AddRange([head, progress, buttons]);
        Children.Add(art);
        Children.Add(column);
        Show();
    }

    public void Pull() => ListWanted?.Invoke();

    /// 正在放的这首的歌词，没有就是空的。
    public IReadOnlyList<LyricLine> Lyrics { set => head.Lyrics = value; }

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
            picture = CoverPicture.Read(cover);
            art.Background = picture is null ? Look.Glass : new ImageBrush(picture) { Stretch = Stretch.UniformToFill };
            art.Child = picture is null ? Look.Picture(media.Kind == MediaKind.Music ? Icon.Note : Icon.Play, Look.Dim) : null;
        }
        var color = CoverColor.Of(media.Cover);
        total.Text = room.Text = Format(media.Duration);
        scrubber.Tint = color;
        scrubber.Session = media;
        head.Set(media.Title, media.Artist.Length > 0 ? media.Artist : media.AppName, color, media.IsPlaying);
        // 没有时长就没有进度这一行，剩下三样整个竖着居中。
        progress.IsVisible = media.Duration > TimeSpan.Zero;
        column.VerticalAlignment = progress.IsVisible ? VerticalAlignment.Top : VerticalAlignment.Center;
        column.Margin = new Thickness(Left, progress.IsVisible ? Top : 0, Right, 0);

        var wanted = (object)(media.Kind, media.IsPlaying, media.CanSeek, media.CanNext, media.CanPrevious);
        if (Equals(wanted, shownButtons)) return;
        shownButtons = wanted;
        buttons.Children.Clear();
        var play = Button(media.IsPlaying ? PauseShape() : PlayShape(), media.IsPlaying ? "暂停" : "播放", () => send(MediaCommand.PlayPause));
        if (media.Kind == MediaKind.Music)
            buttons.Children.AddRange([
                Button(Shape("M13,1 V17 L1,9 Z M25,1 V17 L13,9 Z", 26, 18), "上一首", () => send(MediaCommand.Previous), media.CanPrevious), play,
                Button(Shape("M1,1 V17 L13,9 Z M13,1 V17 L25,9 Z", 26, 18), "下一首", () => send(MediaCommand.Next), media.CanNext),
            ]);
        else if (media.CanSeek)
            buttons.Children.AddRange([Button(Larger(Icon.Back), "退 10 秒", () => Skip(-10)), play, Button(Larger(Icon.Forward), "进 10 秒", () => Skip(10))]);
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

    private static string Format(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t:mm\\:ss}" : $"{(int)t.TotalMinutes}:{t:ss}";

    /// 时间的数字一样宽，跳秒时不晃。
    private static TextBlock Time()
    {
        var text = Look.One("", 13, color: Gray);
        text.FontFeatures = [FontFeature.Parse("tnum")];
        return text;
    }

    private static Control Shape(string path, double width, double height) => new Avalonia.Controls.Shapes.Path
    {
        Data = Geometry.Parse(path), Fill = Brushes.White, Width = width, Height = height, Stretch = Stretch.None,
    };

    private static Control PauseShape() => Shape(
        "M3.5,1 H7 A1.5,1.5 0 0 1 8.5,2.5 V23.5 A1.5,1.5 0 0 1 7,25 H3.5 A1.5,1.5 0 0 1 2,23.5 V2.5 A1.5,1.5 0 0 1 3.5,1 Z " +
        "M15,1 H18.5 A1.5,1.5 0 0 1 20,2.5 V23.5 A1.5,1.5 0 0 1 18.5,25 H15 A1.5,1.5 0 0 1 13.5,23.5 V2.5 A1.5,1.5 0 0 1 15,1 Z", 22, 26);

    private static Control PlayShape() => Shape("M3,1 V25 L21,13 Z", 22, 26);

    /// 退、进 10 秒先用现成的图标放大。
    private static Control Larger(Icon icon) => new Viewbox { Width = 36, Height = 36, Child = Look.Picture(icon, Brushes.White) };

    /// 点的范围 44，鼠标停上去垫一块圆。
    private static Control Button(Control picture, string name, Action action, bool isEnabled = true)
    {
        picture.HorizontalAlignment = HorizontalAlignment.Center;
        picture.VerticalAlignment = VerticalAlignment.Center;
        var button = new Border
        {
            Width = 44, Height = 44, CornerRadius = new CornerRadius(22), Background = Brushes.Transparent, Child = picture,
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

    /// 进度条：鼠标停上去变粗、露出圆点，能点能拖。软件不让跳就只是看看。
    private sealed class Scrubber : Control
    {
        private static readonly IBrush Track = new SolidColorBrush(Color.FromRgb(51, 51, 54));
        private readonly DispatcherTimer second = new() { Interval = TimeSpan.FromSeconds(1) };
        private MediaSession? session;
        private bool isOver, isAttached;
        private double part;

        public event Action<TimeSpan>? Sought;
        /// 走到的时间变了，左边的数字要跟着换。
        public event Action? Moved;
        public bool IsDragging { get; private set; }
        public IBrush Tint { get; set { field = value; InvalidateVisual(); } } = CoverColor.Of(null);
        /// 拖着时是手指那儿，不然是放到的地方。
        public TimeSpan Where => IsDragging ? (session?.Duration ?? default) * part : session?.Now(DateTimeOffset.Now) ?? default;

        public Scrubber()
        {
            Height = 16;
            second.Tick += (_, _) => Redraw();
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
                Redraw();
            }
        }

        private void Redraw()
        {
            Moved?.Invoke();
            InvalidateVisual();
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
            Redraw();
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (!IsDragging) return;
            e.Handled = true;
            IsDragging = false;
            var to = (session?.Duration ?? default) * part;
            Sought?.Invoke(to);
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            base.OnPointerCaptureLost(e);
            if (!IsDragging) return;
            IsDragging = false;
            Redraw();
        }

        public override void Render(DrawingContext c)
        {
            c.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
            if (session is not { Duration.Ticks: > 0 } s) return;
            var at = Where / s.Duration;
            var isBig = CanSeek && (isOver || IsDragging);
            var height = isBig ? 7 : 5;
            var (y, x) = (Bounds.Height / 2, Bounds.Width * Math.Clamp(at, 0, 1));
            c.DrawRectangle(Track, null, new Rect(0, y - height / 2.0, Bounds.Width, height), height / 2.0, height / 2.0);
            if (x > 0.5) c.DrawRectangle(Tint, null, new Rect(0, y - height / 2.0, Math.Max(x, height), height), height / 2.0, height / 2.0);
            if (isBig) c.DrawEllipse(Tint, null, new Point(x, y), 6, 6);
        }
    }
}

/// 系统没有播放信息，只知道是哪个软件在出声：图标、名字，点右边回到那个窗口。
/// 没有进度，也没有可靠的暂停，就不放那些按钮。
public sealed class LoudPage : Panel, IShaped, IPullable, IHasCover
{
    private readonly Border icon = new() { Width = 34, Height = 34, CornerRadius = new CornerRadius(8), ClipToBounds = true, VerticalAlignment = VerticalAlignment.Center };

    /// 什么软件，看有没有换了一个。
    public string App { get; }
    public event Action? ListWanted;

    public LoudPage(MediaSession media, Action front)
    {
        App = media.App;
        var picture = CoverPicture.Read(media.Cover);
        icon.Background = picture is null ? Look.Glass : new ImageBrush(picture) { Stretch = Stretch.UniformToFill };
        if (picture is null) icon.Child = Look.Picture(Icon.Note, Look.Dim);
        Children.Add(Pages.Line(icon, Look.One(media.Title, 15, true), Look.Button(Icon.Out, "回到那个窗口", front)));
    }

    public Border? Cover => icon;
    public double LeastWidth => 220;
    public bool Wraps => false;
    public Thickness Edge => new(22, 13, 22, 13);
    public void Pull() => ListWanted?.Invoke();
}
