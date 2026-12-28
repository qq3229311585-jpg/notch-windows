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

    // 黑块和里面的字分开放：黑块自己变大变小，字不跟着挤。
    private readonly Blob shape = new();
    private readonly Border host = new() { Width = OpenWidth, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
    private readonly Handover handover = new();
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
        all.Children.Add(handover);
        // 字换行变高了，黑块跟着变。
        host.SizeChanged += (_, e) => { if (IsOpen && host.Child is not Voice) shape.Resize(new Size(OpenWidth, e.NewSize.Height), 20, animated: true); };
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
        var before = host.Child as Voice;
        IsOpen = true;
        Width = OpenWidth;
        var top = desktop.TopInset > 0 ? desktop.TopInset + 6 : 15;
        host.Padding = new Thickness(18, top, 18, 15);
        host.Child = page;
        host.Measure(new Size(OpenWidth, double.PositiveInfinity));
        var size = new Size(OpenWidth, host.DesiredSize.Height);
        if (page is Voice voice)
        {
            size = new Size(ListenWidth, voice.Motion == Motion.Dot ? size.Height : desktop.TopInset > 0 ? desktop.TopInset + 14 : 34);
            voice.Floor = size.Height - top;
            voice.Shaped += shape.Sag;
        }
        // 本来就开着，就从现在的大小长过去；刚滑下来的，直接是该有的大小。
        shape.Resize(size, 20, animated: wasOpen);
        handover.Stop();
        if (wasOpen)
        {
            if (page is not Voice)
            {
                var isHanded = before?.IsFinished == true;
                if (isHanded) handover.Play(before!.Motion, before.Bead.Center + new Point((OpenWidth - before.Width) / 2, top),
                    before.Bead.Radius, line: top - 3, floor: size.Height);
                _ = Appear(page, TimeSpan.FromMilliseconds(isHanded ? 330 : 130));
            }
            return;
        }
        if (!staysVisible) Move("translateY(-240px)", animated: false);
        Reveal();
        Dispatcher.UIThread.Post(() => Move("translateY(0px)", animated: true), DispatcherPriority.Background);
    }

    /// 黑块先长开，字再从下面一点浮上来。刚收尾时多等一下，让横线先升上去，不压着字。
    private static async Task Appear(Control part, TimeSpan delay)
    {
        KeyFrame At(double cue, double opacity, double y) => new()
        {
            Cue = new Cue(cue),
            Setters = { new Avalonia.Styling.Setter(OpacityProperty, opacity), new Avalonia.Styling.Setter(TranslateTransform.YProperty, y) },
        };
        part.Opacity = 0;
        await new Animation
        {
            Delay = delay, Duration = TimeSpan.FromMilliseconds(320), FillMode = FillMode.Both, Easing = new CubicEaseOut(),
            Children = { At(0, 0, 8), At(1, 1, 0) },
        }.RunAsync(part);
        part.Opacity = 1;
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
        host.Padding = default;
        handover.Stop();
        if (!staysVisible) { Hide(); return; }
        Width = RestWidth;
        shape.Resize(new Size(RestWidth, RestHeight), 12, animated: false);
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
