using System.Text.Json;
using System.Text.Json.Serialization;

namespace Notch.Core;

/// 平常的样子。
public enum RestMode { Hidden, Visible }

/// 全屏时有提醒怎么办。
public enum FullscreenMode { Wait, Show }

public sealed record Settings
{
    public RestMode Rest { get; init; } = RestMode.Hidden;
    public FullscreenMode Fullscreen { get; init; } = FullscreenMode.Wait;

    [JsonIgnore]
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Notch", "settings.json");

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true, Converters = { new JsonStringEnumConverter() },
    };

    /// 文件没有或者坏了，就用默认的。
    public static Settings Load(string path)
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), Options) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // 先写到旁边再换过去，写一半断电也不会坏。
        var part = path + ".part";
        File.WriteAllText(part, JsonSerializer.Serialize(this, Options));
        File.Move(part, path, true);
    }
}
