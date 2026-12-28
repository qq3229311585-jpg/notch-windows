using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Notch;
using Notch.Core;

/// 设置窗口的每一种样子。用法：dotnet run --project Shots -- 输出文件夹 settings
static class SettingsShots
{
    public static void Draw(string folder)
    {
        static DavCalendar Make(string name, string color, bool canWrite = true) =>
            new(new Uri($"https://p00-caldav.icloud.com/0/calendars/{Uri.EscapeDataString(name)}/"), name, color, canWrite, "");
        var calendars = new[] { Make("家庭", "#1BADF8"), Make("工作", "#FF9500"), Make("同事共享的排班和会议室预订日历（只能看）", "#CB30E0", false) };
        var off = new SettingsState(new(), [], null, false, false, false);
        var on = off with { Settings = new Settings { Account = "example@icloud.com" }, Calendars = calendars, HasKey = true };
        var chosen = on with { Settings = on.Settings with { Calendar = calendars[0].Path, SkippedCalendars = [calendars[2].Path] } };
        Shoot("1-没连", off, _ => { });
        Shoot("2-缺东西", off, w => w.Submit());
        Shoot("3-怎么弄", off, w => w.Unfold(help: true));
        Shoot("4-连接中", off, w => w.Wait());
        Shoot("5-密码不对", off, w => w.Done(SyncTrouble.BadPassword));
        Shoot("6-正在读", on with { Calendars = [] }, _ => { });
        Shoot("7-还没选", on, _ => { });
        Shoot("8-下拉", chosen, w => w.Unfold(list: true));
        Shoot("9-选好了", chosen with { StartsWithSystem = null, HasNotch = true }, _ => { });
        Shoot("10-没网", chosen with { Trouble = SyncTrouble.Offline }, _ => { });
        Shoot("11-密码失效", chosen with { Trouble = SyncTrouble.BadPassword }, _ => { });
        Shoot("13-要退出", chosen with { StartsWithSystem = true }, w => w.Unfold(leaving: true));
        Shoot("12-填了字", off, w => Type(w, "example@icloud.com", "abcd-efgh-ijkl-mnop"));

        void Shoot(string name, SettingsState state, Action<SettingsWindow> act)
        {
            var window = new SettingsWindow { FontFamily = new FontFamily("PingFang SC") };
            window.Show(state);
            window.Show();
            act(window);
            for (var i = 0; i < 12; i++) { Thread.Sleep(40); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Avalonia.Threading.Dispatcher.UIThread.RunJobs(); }
            using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("没画出来");
            using var file = File.Create(Path.Combine(folder, name + ".png"));
            frame.Save(file, new PngBitmapEncoderOptions());
            window.Close();
        }

        // 真的敲进去，看输入框认不认字。
        static void Type(SettingsWindow window, params string[] texts)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            foreach (var (box, text) in window.GetVisualDescendants().OfType<Avalonia.Controls.TextBox>().ToList().Zip(texts))
            {
                box.Focus();
                window.KeyTextInput(text);
            }
        }
    }
}
