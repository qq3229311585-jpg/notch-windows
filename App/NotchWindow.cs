using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Notch.Platform;

namespace Notch;

/// 那块黑的。平常藏在屏幕上边外面，有事滑下来。
public sealed class NotchWindow : Window
{
    public const double OpenWidth = 320, RestWidth = 180, RestHeight = 26;
    private static readonly TimeSpan Slide = TimeSpan.FromMilliseconds(380);

    private const double ListenWidth = 200;
    private static readonly TimeSpan Grow = TimeSpan.FromMilliseconds(320);

    // 黑块和里面的字分开放：黑块自己变大变小，字不跟着挤。
    private readonly Border shape = new()
    {
        Background = Brushes.Black, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
    };
    private readonly Border host = new() { Width = OpenWidth, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
    private readonly Panel all = new();
    private readonly IDesktop desktop;
    private DispatcherTimer? closing;
    private bool isPrepared;
    private bool staysVisible;

    public bool IsOpen { get; private set; }

    public NotchWindow(IDesktop desktop)
    {
        this.desktop = desktop;
        Title = "Notch";
        WindowDecorations = WindowDecorations.None;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        CanResize = false;
        SizeToContent = SizeToContent.Height;
        Width = OpenWidth;
        FontFamily = new FontFamily("Microsoft YaHei UI, PingFang SC, sans-serif");
        all.Transitions = [new TransformOperationsTransition
        {
            Property = RenderTransformProperty, Duration = Slide, Easing = new CubicEaseOut(),
        }];
        all.Children.Add(shape);
        all.Children.Add(host);
        host.SizeChanged += (_, e) => { if (IsOpen) shape.Height = e.NewSize.Height; };
        Content = all;
        SizeChanged += (_, _) => Place();
    }

    /// 平常露不露一小块。
    public bool StaysVisible
    {
        get => staysVisible;
        set
        {
            staysVisible = value;
            if (!IsOpen) Rest();
        }
    }

    public void Open(Control page)
    {
        closing?.Stop();
        var wasOpen = IsOpen;
        IsOpen = true;
        Width = OpenWidth;
        // 本来就开着，就从现在的大小长过去；刚滑下来的，直接是该有的大小。
        shape.Transitions = wasOpen
            ? [Growing(WidthProperty), Growing(HeightProperty)]
            : null;
        shape.Width = page is Voice ? ListenWidth : OpenWidth;
        shape.CornerRadius = new CornerRadius(0, 0, 20, 20);
        host.Padding = new Thickness(18, desktop.TopInset > 0 ? desktop.TopInset + 6 : 15, 18, 15);
        host.Child = page;
        if (wasOpen)
        {
            // 黑块先长开，字再浮出来。滑过来的圆圈不跟着变淡，字等它到了再出来，不会压在一起。
            var delay = TimeSpan.FromMilliseconds(HasMark(page) ? 270 : 130);
            foreach (var part in Texts(page)) _ = Appear(part, delay);
            return;
        }
        host.Measure(new Size(OpenWidth, double.PositiveInfinity));
        shape.Height = host.DesiredSize.Height;
        if (!staysVisible) Move("translateY(-240px)", animated: false);
        Reveal();
        Dispatcher.UIThread.Post(() => Move("translateY(0px)", animated: true), DispatcherPriority.Background);

        static DoubleTransition Growing(AvaloniaProperty property) => new() { Property = property, Duration = Grow, Easing = new CubicEaseOut() };
    }

    /// 刚打开时先在看不见的地方画一遍。不然第一张卡片出来时才去找字体，会卡小半秒。
    public void Warm(Control page)
    {
        if (IsOpen || host.Child is not null) return;
        host.Child = page;
        host.Measure(new Size(OpenWidth, double.PositiveInfinity));
        host.Arrange(new Rect(host.DesiredSize));
        using (var nowhere = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)OpenWidth, 160))) nowhere.Render(host);
        host.Child = null;
    }

    private static IEnumerable<Control> Texts(Control part) => part switch
    {
        Voice or Mark => [],
        Panel panel when panel.Children.Any(HasMark) => panel.Children.SelectMany(Texts),
        _ => [part],
    };

    private static bool HasMark(Control part) => part is Mark || (part is Panel panel && panel.Children.Any(HasMark));

    private static Task Appear(Control part, TimeSpan delay)
    {
        part.Opacity = 0;
        var fade = new Animation
        {
            Delay = delay, Duration = TimeSpan.FromMilliseconds(260), FillMode = FillMode.Both,
            Easing = new CubicEaseOut(),
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Avalonia.Styling.Setter(OpacityProperty, 0.0) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Avalonia.Styling.Setter(OpacityProperty, 1.0) } },
            },
        };
        return Run();

        async Task Run()
        {
            await fade.RunAsync(part);
            part.Opacity = 1;
        }
    }

    public void Close(Action? then = null)
    {
        if (!IsOpen) return;
        IsOpen = false;
        Move("translateY(-240px)", animated: true);
        closing = new DispatcherTimer { Interval = Slide };
        closing.Tick += (_, _) =>
        {
            closing?.Stop();
            Rest();
            then?.Invoke();
        };
        closing.Start();
    }

    private void Rest()
    {
        host.Child = null;
        shape.Transitions = null;
        if (!staysVisible) { Hide(); return; }
        Width = shape.Width = RestWidth;
        shape.Height = RestHeight;
        host.Padding = default;
        shape.CornerRadius = new CornerRadius(0, 0, 12, 12);
        Move("translateY(0px)", animated: true);
        Reveal();
    }

    private void Reveal()
    {
        if (!IsVisible) Show();
        if (!isPrepared) desktop.Prepare(this);
        isPrepared = true;
        Place();
    }

    private void Move(string where, bool animated)
    {
        var transitions = all.Transitions;
        if (!animated) all.Transitions = null;
        all.RenderTransform = TransformOperations.Parse(where);
        if (!animated) all.Transitions = transitions;
    }

    /// 主屏幕最上面正中间。
    private void Place()
    {
        if (Screens.Primary is not { } screen) return;
        var width = (int)(Width * (OperatingSystem.IsMacOS() ? 1 : screen.Scaling));
        Position = new PixelPoint(screen.Bounds.X + (ScreenWidth(screen) - width) / 2, screen.Bounds.Y);
    }

    private static int ScreenWidth(Avalonia.Platform.Screen screen) => screen.Bounds.Width;

    /// 鼠标是不是顶到了最上面正中间，或者就在弹窗上。
    public bool IsPointed((double X, double Y) cursor)
    {
        if (Screens.Primary is not { } screen) return false;
        var scale = OperatingSystem.IsMacOS() ? 1 : screen.Scaling;
        var x = Math.Abs(cursor.X - (screen.Bounds.X + ScreenWidth(screen) / 2.0));
        var y = cursor.Y - screen.Bounds.Y;
        if (IsOpen) return x <= OpenWidth / 2 * scale && y >= 0 && y <= Bounds.Height * scale;
        var height = staysVisible ? RestHeight * scale : 1;
        return x <= RestWidth / 2 * scale && y >= 0 && y <= height;
    }
}
