namespace Notch.Core;

/// 平常的样子。
public enum RestMode { Hidden, Visible }

/// 全屏时有提醒怎么办。
public enum FullscreenMode { Wait, Show }

public sealed record Settings
{
    public RestMode Rest { get; init; } = RestMode.Hidden;
    public FullscreenMode Fullscreen { get; init; } = FullscreenMode.Wait;
    /// 提示音。
    public bool Sounds { get; init; } = true;

    public static string DefaultPath => Path.Combine(Store.Folder, "settings.json");

    public static Settings Load(string path) => Store.Load<Settings>(path) ?? new();
    public void Save(string path) => Store.Save(path, this);
}
