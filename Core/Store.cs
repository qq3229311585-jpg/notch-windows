using System.Text.Json;
using System.Text.Json.Serialization;

namespace Notch.Core;

/// 存在电脑上的小文件。
public static class Store
{
    public static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Notch");

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true, Converters = { new JsonStringEnumConverter() },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// 文件没有或者坏了，就是 null。
    public static T? Load<T>(string path) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    public static void Save<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // 先写到旁边再换过去，写一半断电也不会坏。
        var part = path + ".part";
        File.WriteAllText(part, JsonSerializer.Serialize(value, Options));
        // 杀毒软件会正好在看这个文件，等一下就好。
        for (var i = 0; ; i++)
            try { File.Move(part, path, true); return; }
            catch (Exception e) when (i < 5 && e is (IOException or UnauthorizedAccessException)) { Thread.Sleep(20); }
    }
}
