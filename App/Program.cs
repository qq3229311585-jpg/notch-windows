using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Notch.Core;
using Notch.Platform;

namespace Notch;

public static class Program
{
    [STAThread]
    public static void Main(string[] args) => AppBuilder.Configure<NotchApp>()
        .UsePlatformDetect()
        .With(new MacOSPlatformOptions { ShowInDock = false })
        .StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
}

public sealed class NotchApp : Application
{
    /// 这么久没碰键盘鼠标，也没在放东西，就当人不在。
    private static readonly TimeSpan Away = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan Dwell = TimeSpan.FromMilliseconds(400);

    private Settings settings = new();
    private ReminderQueue queue = null!;
    private IDesktop desktop = null!;
    private NotchWindow window = null!;
#if WINDOWS
    private readonly IMediaWatcher? player = new WindowsMedia();
#else
    // Mac 上只试弹窗和语音，识别播放要到 Windows 上试。
    private readonly IMediaWatcher? player = null;
#endif
    private MediaSession? media;
    private DuePage? due;
    private DispatcherTimer? leaving;
    private bool isPeeking, isListening;
    private DateTime? pointedSince, leftSince;
    private int demos;

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime life) return;
        settings = Settings.Load(Settings.DefaultPath);
        queue = new ReminderQueue(settings);
#if WINDOWS
        desktop = new WindowsDesktop();
#else
        desktop = new MacDesktop();
#endif
        window = new NotchWindow(desktop) { StaysVisible = settings.Rest == RestMode.Visible };
        desktop.TalkStarted += Listen;
        desktop.TalkEnded += () => Heard();
        desktop.TalkCancelled += () => { if (isListening) { isListening = false; window.Close(); } };
        if (player is not null)
        {
            player.Changed += now => Dispatcher.UIThread.Post(() => { media = now; if (isPeeking) Peek(); });
            _ = player.StartAsync();
        }
        AddTray(life);
        var clock = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        clock.Tick += (_, _) => Beat();
        clock.Start();
        life.Exit += (_, _) => { player?.Dispose(); desktop.Dispose(); };
        if (life.Args?.Contains("--demo") == true) Demo();
        base.OnFrameworkInitializationCompleted();
    }

    private void Beat()
    {
        var isPointed = window.IsPointed(desktop.Cursor);
        if (due is not null && due.Fuse.IsHeld != isPointed && leaving is null) due.Fuse.IsHeld = isPointed;
        if (!window.IsOpen && leaving is null)
        {
            var around = new Surroundings(desktop.IsFullscreen, desktop.Idle > Away && media?.IsPlaying != true);
            if (queue.Tick(DateTimeOffset.Now, around) is { } reminder) { ShowDue(reminder); return; }
            // 停一下才下来，路过不算。
            pointedSince = isPointed ? pointedSince ?? DateTime.UtcNow : null;
            if (DateTime.UtcNow - pointedSince > Dwell && !around.IsFullscreen) { isPeeking = true; Peek(); }
        }
        else if (isPeeking)
        {
            leftSince = isPointed ? null : leftSince ?? DateTime.UtcNow;
            if (DateTime.UtcNow - leftSince > Dwell) { isPeeking = false; pointedSince = leftSince = null; window.Close(); }
        }
    }

    private void Peek() => window.Open(Pages.Today(queue.Pending, media, command => _ = player?.SendAsync(command)));

    private void ShowDue(Reminder reminder)
    {
        isPeeking = false;
        due = new DuePage(reminder, DateTimeOffset.Now);
        due.Completed += () => { queue.Complete(); LeaveAfter(1.6); };
        due.Snoozed += minutes => { queue.Snooze(DateTimeOffset.Now, minutes); LeaveAfter(1.4); };
        due.Fuse.Finished += () => { queue.Ignore(DateTimeOffset.Now); due = null; window.Close(); };
        window.Open(due);
    }

    private void LeaveAfter(double seconds)
    {
        leaving?.Stop();
        leaving = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        leaving.Tick += (_, _) => { leaving?.Stop(); leaving = null; due = null; isListening = false; window.Close(); };
        leaving.Start();
    }

    private void Listen()
    {
        // 正弹着提醒时先不打断它。
        if (due is not null) return;
        leaving?.Stop();
        leaving = null;
        isPeeking = false;
        isListening = true;
        window.Open(Pages.Listening(null, out _));
    }

    /// 语音和 AI 接在这里。
    private void Heard()
    {
        if (!isListening) return;
        window.Open(Pages.Message("快捷键好用", "语音和 AI 还没接上"));
        LeaveAfter(1.8);
    }

    /// 弹一条假的，不碰日历。
    private void Demo() => queue.Add(new Reminder($"demo-{++demos}", "取快递", DateTimeOffset.Now.AddSeconds(2), "菜鸟驿站"));

    private void Change(Settings next)
    {
        settings = queue.Settings = next;
        window.StaysVisible = next.Rest == RestMode.Visible;
        try { next.Save(Settings.DefaultPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine($"设置没存上：{e.Message}"); }
    }

    private void AddTray(IClassicDesktopStyleApplicationLifetime life)
    {
        NativeMenuItem Item(string text, Action run)
        {
            var item = new NativeMenuItem(text);
            item.Click += (_, _) => run();
            return item;
        }
        NativeMenuItem Option(string text, Func<bool> isOn, Action flip)
        {
            var item = new NativeMenuItem(text) { ToggleType = MenuItemToggleType.CheckBox, IsChecked = isOn() };
            item.Click += (_, _) => { flip(); item.IsChecked = isOn(); };
            return item;
        }
        var menu = new NativeMenu
        {
            Option("平常露一小块", () => settings.Rest == RestMode.Visible, () => Change(settings with
                { Rest = settings.Rest == RestMode.Visible ? RestMode.Hidden : RestMode.Visible })),
            Option("全屏时照样弹", () => settings.Fullscreen == FullscreenMode.Show, () => Change(settings with
                { Fullscreen = settings.Fullscreen == FullscreenMode.Show ? FullscreenMode.Wait : FullscreenMode.Show })),
            new NativeMenuItemSeparator(),
            Item("弹一条假的看看", Demo),
            new NativeMenuItem($"按住 {desktop.TalkKey} 说话") { IsEnabled = false },
            new NativeMenuItemSeparator(),
            Item("退出", () => life.Shutdown()),
        };
        TrayIcon.SetIcons(this, [new TrayIcon { Icon = Mark(), ToolTipText = "Notch", Menu = menu }]);
    }

    /// 一小块刘海，当图标。
    private static WindowIcon Mark()
    {
        using var image = new RenderTargetBitmap(new PixelSize(32, 32));
        using (var c = image.CreateDrawingContext())
        {
            c.DrawRectangle(Look.Tint, null, new Rect(1, 5, 30, 22), 5, 5);
            c.DrawRectangle(Brushes.Black, null, new Rect(9, 5, 14, 8), 2, 2);
        }
        var stream = new MemoryStream();
        image.Save(stream, new PngBitmapEncoderOptions());
        stream.Position = 0;
        return new WindowIcon(stream);
    }
}
