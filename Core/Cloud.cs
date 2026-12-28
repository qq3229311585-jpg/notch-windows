using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Notch.Core;

public enum Trouble { BadKey, NoMoney, Busy, Offline, Slow, Odd }

public sealed class CloudException(Trouble trouble, Exception? inner = null) : Exception(trouble.ToString(), inner)
{
    public Trouble Trouble { get; } = trouble;
}

/// 千问平台：语音转文字和 AI 用同一把密钥。
public sealed class Cloud(string key, HttpMessageHandler? handler = null) : IDisposable
{
    public string Key => key;
    public const string Ears = "qwen3-asr-flash", Brain = "deepseek-v4.1-flash";
    private const string Host = "https://dashscope.aliyuncs.com/";
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(12);
    private readonly HttpClient http = new(handler ?? new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(6) })
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };

    /// 这个软件自己的密钥，不跟 Mac 版刘海的混用。
    public static readonly string KeyFile = Path.Combine(Store.Folder, "key.txt");

    /// 跟软件放在同一个文件夹里的那份，整个拷到别的电脑就能用。
    private static readonly string Beside = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath) ?? "", "key.txt");

    public static string? SavedKey() => FindKey(KeyFile) ?? FindKey(Beside);

    /// 文件里 sk- 开头的那一行就是密钥，前面带不带 key= 都认。
    public static string? FindKey(string path)
    {
        try
        {
            return File.ReadLines(path).Select(l => l.Trim())
                .Select(l => l.StartsWith("key=", StringComparison.Ordinal) ? l[4..].Trim() : l)
                .FirstOrDefault(l => l.StartsWith("sk-", StringComparison.Ordinal));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// 刚按下键就先把线接上，松手后能快一点。接不上也不要紧。
    public async Task WarmAsync()
    {
        try
        {
            using var limit = new CancellationTokenSource(Patience);
            using var _ = await http.GetAsync(Host, limit.Token);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { }
    }

    public async Task<string> TranscribeAsync(byte[] wav, CancellationToken stop)
    {
        var reply = await PostAsync(new JsonObject
        {
            ["model"] = Ears,
            ["messages"] = new JsonArray(new JsonObject
            {
                ["role"] = "user",
                ["content"] = new JsonArray(new JsonObject
                {
                    ["type"] = "input_audio",
                    ["input_audio"] = new JsonObject { ["data"] = "data:audio/wav;base64," + Convert.ToBase64String(wav) },
                }),
            }),
            ["asr_options"] = new JsonObject { ["language"] = "zh", ["enable_itn"] = false },
        }, stop);
        return ((string?)reply["content"] ?? "").Trim();
    }

    /// 发一轮对话，拿回 AI 的那条消息。
    public Task<JsonObject> AskAsync(JsonArray messages, JsonArray tools, CancellationToken stop) => PostAsync(new JsonObject
    {
        ["model"] = Brain, ["temperature"] = 0, ["enable_thinking"] = false,
        ["tools"] = tools.DeepClone(), ["tool_choice"] = "auto", ["messages"] = messages.DeepClone(),
    }, stop);

    private async Task<JsonObject> PostAsync(JsonObject body, CancellationToken stop)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(Patience);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Host + "compatible-mode/v1/chat/completions")
            {
                Content = JsonContent.Create<JsonNode>(body),
                Headers = { Authorization = new AuthenticationHeaderValue("Bearer", key) },
            };
            using var response = await http.SendAsync(request, limit.Token);
            var text = await response.Content.ReadAsStringAsync(limit.Token);
            if (!response.IsSuccessStatusCode)
                throw new CloudException(text.Contains("Arrearage", StringComparison.Ordinal) ? Trouble.NoMoney : response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => Trouble.BadKey,
                    HttpStatusCode.TooManyRequests => Trouble.Busy,
                    _ => Trouble.Odd,
                });
            return JsonNode.Parse(text)?["choices"]?[0]?["message"] as JsonObject ?? throw new CloudException(Trouble.Odd);
        }
        catch (OperationCanceledException e) when (!stop.IsCancellationRequested) { throw new CloudException(Trouble.Slow, e); }
        catch (HttpRequestException e) { throw new CloudException(Trouble.Offline, e); }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException) { throw new CloudException(Trouble.Odd, e); }
    }

    public void Dispose() => http.Dispose();
}
