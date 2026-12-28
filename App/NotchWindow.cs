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

    private readonly Border shape = new() { Background = Brushes.Black, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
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
        shape.Transitions = [new TransformOperationsTransition
        {
            Property = RenderTransformProperty, Duration = Slide, Easing = new CubicEaseOut(),
        }];
        Content = shape;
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
        shape.Width = OpenWidth;
        shape.Height = double.NaN;
        shape.CornerRadius = new CornerRadius(0, 0, 20, 20);
        shape.Padding = new Thickness(18, desktop.TopInset > 0 ? desktop.TopInset + 6 : 15, 18, 15);
        shape.Child = page;
        if (wasOpen) return;
        if (!staysVisible) Move("translateY(-240px)", animated: false);
        Reveal();
        Dispatcher.UIThread.Post(() => Move("translateY(0px)", animated: true), DispatcherPriority.Background);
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
        shape.Child = null;
        if (!staysVisible) { Hide(); return; }
        Width = shape.Width = RestWidth;
        shape.Height = RestHeight;
        shape.Padding = default;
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
        var transitions = shape.Transitions;
        if (!animated) shape.Transitions = null;
        shape.RenderTransform = TransformOperations.Parse(where);
        if (!animated) shape.Transitions = transitions;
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
