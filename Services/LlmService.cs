using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SelectionAssistant.Models;

namespace SelectionAssistant.Services;

public enum LlmErrorKind
{
    Unknown,
    Auth,
    Permission,
    NotFound,
    RateLimit,
    Server,
    Network,
    Timeout,
    Empty,
}

/// <summary>带用户可读文案的模型调用异常。</summary>
public sealed class LlmException : Exception
{
    public LlmException(LlmErrorKind kind, string message, int? statusCode = null, Exception? inner = null)
        : base(message, inner)
    {
        Kind = kind;
        StatusCode = statusCode;
    }

    public LlmErrorKind Kind { get; }

    public int? StatusCode { get; }

    /// <summary>限流时服务端建议的等待时间。</summary>
    public TimeSpan? RetryAfter { get; init; }
}

/// <summary>
/// OpenAI 兼容的流式对话接口，默认指向 DeepSeek。
/// </summary>
public sealed class LlmService
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromMinutes(5),
    };

    private const int MaxRetries = 2;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    // ---------- 消息构造 ----------

    /// <summary>
    /// 把动作模板展开成 system + user 两条消息。
    /// Prompt 里的占位符支持 {text} / {{text}} 两种写法，兼容旧配置。
    /// </summary>
    public static List<(string Role, string Content)> BuildMessages(
        SelectionAction action,
        string text,
        string? question = null)
    {
        var cfg = App.Config;
        var language = string.IsNullOrWhiteSpace(cfg.TargetLanguage) ? "简体中文" : cfg.TargetLanguage;

        var user = Fill(action.Prompt, text, language, question);

        // 模板里没写占位符时，把原文补在末尾，避免动作完全看不到内容。
        if (!ContainsPlaceholder(action.Prompt, "text") && !string.IsNullOrWhiteSpace(text))
        {
            user += "\n\n<selection>\n" + text + "\n</selection>";
        }

        if (string.IsNullOrWhiteSpace(user))
        {
            user = text;
        }

        var messages = new List<(string, string)>(2);

        var system = Fill(action.SystemPrompt, text, language, question);
        if (!string.IsNullOrWhiteSpace(system))
        {
            messages.Add(("system", system.Trim()));
        }

        messages.Add(("user", user.Trim()));
        return messages;
    }

    private static string Fill(string template, string text, string language, string? question)
    {
        if (string.IsNullOrEmpty(template)) return "";

        // 先把「不在原文里」的占位符换掉，最后再换原文，
        // 避免原文里恰好含有 {language} 这类字样时被二次替换。
        return template
            .Replace("{{language}}", language, StringComparison.Ordinal)
            .Replace("{{question}}", question ?? "", StringComparison.Ordinal)
            .Replace("{{text}}", text, StringComparison.Ordinal)
            .Replace("{language}", language, StringComparison.Ordinal)
            .Replace("{question}", question ?? "", StringComparison.Ordinal)
            .Replace("{text}", text, StringComparison.Ordinal);
    }

    private static bool ContainsPlaceholder(string template, string name) =>
        template.Contains("{" + name + "}", StringComparison.Ordinal);

    // ---------- 流式 ----------

    public async IAsyncEnumerable<string> StreamChatAsync(
        IReadOnlyList<(string Role, string Content)> messages,
        string? modelOverride = null,
        double? temperature = null,
        string? imageDataUri = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var (baseUrl, apiKey) = ResolveEndpoint(imageDataUri is not null);

        var payload = BuildPayload(messages, modelOverride, temperature, imageDataUri, stream: true);
        var model = modelOverride ?? App.Config.Model;

        using var response = await SendAsync(baseUrl, apiKey, payload, model, ct);
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream);

        var firstToken = true;
        var started = Environment.TickCount64;

        while (!reader.EndOfStream)
        {
            ct.ThrowIfCancellationRequested();

            var line = await reader.ReadLineAsync(ct);
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;

            var data = line[5..].Trim();
            if (data == "[DONE]") break;

            string? delta = null;
            try
            {
                using var doc = JsonDocument.Parse(data);
                var root = doc.RootElement;

                if (root.TryGetProperty("error", out var err))
                {
                    throw new LlmException(LlmErrorKind.Server, "模型返回错误：" + ReadError(err));
                }

                if (root.TryGetProperty("choices", out var choices) &&
                    choices.GetArrayLength() > 0 &&
                    choices[0].TryGetProperty("delta", out var deltaObj) &&
                    deltaObj.TryGetProperty("content", out var content))
                {
                    delta = content.GetString();
                }
            }
            catch (JsonException)
            {
                // 忽略不完整的心跳行。
            }

            if (string.IsNullOrEmpty(delta)) continue;

            if (firstToken)
            {
                firstToken = false;
                LogService.Write($"流式首字: {Environment.TickCount64 - started}ms 模型={model}");
            }

            yield return delta;
        }

        LogService.Write($"流式结束: {Environment.TickCount64 - started}ms 模型={model}");
    }

    /// <summary>非流式补全，用于搜索关键词这类短输出。</summary>
    public async Task<string> CompleteAsync(
        IReadOnlyList<(string Role, string Content)> messages,
        string? modelOverride = null,
        double? temperature = null,
        int maxTokens = 200,
        CancellationToken ct = default)
    {
        var (baseUrl, apiKey) = ResolveEndpoint(false);
        var payload = BuildPayload(messages, modelOverride, temperature, null, stream: false, maxTokens);
        var model = modelOverride ?? App.Config.Model;

        using var response = await SendAsync(baseUrl, apiKey, payload, model, ct);
        var body = await response.Content.ReadAsStringAsync(ct);

        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            if (root.TryGetProperty("error", out var err))
            {
                throw new LlmException(LlmErrorKind.Server, "模型返回错误：" + ReadError(err));
            }

            if (root.TryGetProperty("choices", out var choices) &&
                choices.GetArrayLength() > 0 &&
                choices[0].TryGetProperty("message", out var msg) &&
                msg.TryGetProperty("content", out var content))
            {
                return content.GetString()?.Trim() ?? "";
            }
        }
        catch (JsonException ex)
        {
            throw new LlmException(LlmErrorKind.Unknown, "模型返回的内容无法解析。", inner: ex);
        }

        throw new LlmException(LlmErrorKind.Empty, "模型没有返回内容。");
    }

    // ---------- 请求 ----------

    private static (string BaseUrl, string ApiKey) ResolveEndpoint(bool vision)
    {
        var cfg = App.Config;

        if (vision)
        {
            // 填了单独的视觉 Key 就用它；没填就跟随主接口（deepseek-flash 本身能看图）。
            if (!string.IsNullOrWhiteSpace(cfg.VisionApiKey))
            {
                var url = string.IsNullOrWhiteSpace(cfg.VisionApiBaseUrl) ? cfg.ApiBaseUrl : cfg.VisionApiBaseUrl;
                return (url.TrimEnd('/'), cfg.VisionApiKey);
            }

            if (string.IsNullOrWhiteSpace(cfg.ApiKey))
            {
                throw new LlmException(LlmErrorKind.Auth, "还没有填写 API Key，请在设置里填写。");
            }

            return (cfg.ApiBaseUrl.TrimEnd('/'), cfg.ApiKey);
        }

        if (string.IsNullOrWhiteSpace(cfg.ApiKey))
        {
            throw new LlmException(LlmErrorKind.Auth, "还没有填写 API Key，请在设置里填写。");
        }

        return (cfg.ApiBaseUrl.TrimEnd('/'), cfg.ApiKey);
    }

    private static string BuildPayload(
        IReadOnlyList<(string Role, string Content)> messages,
        string? modelOverride,
        double? temperature,
        string? imageDataUri,
        bool stream,
        int maxTokens = 0)
    {
        var cfg = App.Config;

        // 图片挂到第一条 user 消息上：多轮追问时图片仍然留在上下文里。
        var firstUserIndex = -1;
        if (imageDataUri is not null)
        {
            for (var i = 0; i < messages.Count; i++)
            {
                if (messages[i].Role == "user")
                {
                    firstUserIndex = i;
                    break;
                }
            }
        }

        var array = new JsonArray();
        for (var i = 0; i < messages.Count; i++)
        {
            var (role, content) = messages[i];

            if (i == firstUserIndex)
            {
                var parts = new JsonArray
                {
                    new JsonObject { ["type"] = "text", ["text"] = content },
                    new JsonObject
                    {
                        ["type"] = "image_url",
                        ["image_url"] = new JsonObject { ["url"] = imageDataUri },
                    },
                };

                array.Add(new JsonObject { ["role"] = role, ["content"] = parts });
            }
            else
            {
                array.Add(new JsonObject { ["role"] = role, ["content"] = content });
            }
        }

        var payload = new JsonObject
        {
            ["model"] = modelOverride is { Length: > 0 } ? modelOverride : cfg.Model,
            ["stream"] = stream,
            ["temperature"] = temperature ?? 0.3,
            ["messages"] = array,
        };

        if (maxTokens > 0) payload["max_tokens"] = maxTokens;

        return payload.ToJsonString(JsonOptions);
    }

    private static async Task<HttpResponseMessage> SendAsync(
        string baseUrl,
        string apiKey,
        string payload,
        string model,
        CancellationToken ct)
    {
        var url = baseUrl + "/chat/completions";
        var attempt = 0;
        var started = Environment.TickCount64;

        while (true)
        {
            ct.ThrowIfCancellationRequested();

            HttpResponseMessage response;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, url);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                request.Content = new StringContent(payload, Encoding.UTF8, "application/json");

                response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (TaskCanceledException ex)
            {
                throw new LlmException(LlmErrorKind.Timeout, "请求超时（5 分钟）。网络可能不稳定，稍后重试。", inner: ex);
            }
            catch (HttpRequestException ex)
            {
                if (await ShouldRetryAsync(LlmErrorKind.Network, null, attempt, ct)) { attempt++; continue; }
                throw new LlmException(LlmErrorKind.Network, "连不上模型服务，请检查网络或 API 地址。", inner: ex);
            }

            if (response.IsSuccessStatusCode)
            {
                LogService.Write($"请求成功: {Environment.TickCount64 - started}ms 模型={model} 重试={attempt}");
                return response;
            }

            var status = (int)response.StatusCode;
            var body = await response.Content.ReadAsStringAsync(ct);
            response.Dispose();

            var kind = status switch
            {
                401 => LlmErrorKind.Auth,
                403 => LlmErrorKind.Permission,
                404 => LlmErrorKind.NotFound,
                429 => LlmErrorKind.RateLimit,
                >= 500 => LlmErrorKind.Server,
                _ => LlmErrorKind.Unknown,
            };

            LogService.Write($"请求失败: status={status} kind={kind} 模型={model} body={Shorten(body, 200)}");

            if (await ShouldRetryAsync(kind, null, attempt, ct))
            {
                attempt++;
                continue;
            }

            throw new LlmException(kind, DescribeStatus(kind, status, body), status);
        }
    }

    private static async Task<bool> ShouldRetryAsync(LlmErrorKind kind, TimeSpan? retryAfter, int attempt, CancellationToken ct)
    {
        if (attempt >= MaxRetries) return false;
        if (kind is not (LlmErrorKind.RateLimit or LlmErrorKind.Server or LlmErrorKind.Network)) return false;

        var delay = retryAfter ?? TimeSpan.FromMilliseconds(600 * Math.Pow(2, attempt));
        LogService.Write($"重试 {attempt + 1}/{MaxRetries}，等待 {delay.TotalMilliseconds:F0}ms");

        try
        {
            await Task.Delay(delay, ct);
        }
        catch (OperationCanceledException)
        {
            return false;
        }

        return true;
    }

    private static string DescribeStatus(LlmErrorKind kind, int status, string body) => kind switch
    {
        LlmErrorKind.Auth => "API Key 无效或已过期（401）。请到设置里重新填写。",
        LlmErrorKind.Permission => "当前 Key 没有访问该模型的权限（403）。",
        LlmErrorKind.NotFound => $"模型不存在（404）。请检查模型名是否正确：{Shorten(body, 120)}",
        LlmErrorKind.RateLimit => "请求太频繁（429），已经自动重试仍未成功。稍等几秒再试。",
        LlmErrorKind.Server => $"模型服务暂时异常（{status}）。这不是你的问题，稍后重试。",
        _ => $"请求失败（{status}）：{Shorten(body, 160)}",
    };

    /// <summary>拉取服务商的模型列表，失败时返回空列表（调用方回退到手填）。</summary>
    public static async Task<List<string>> ListModelsAsync(
        string baseUrl,
        string apiKey,
        CancellationToken ct = default)
    {
        var result = new List<string>();

        if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(apiKey)) return result;

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, baseUrl.TrimEnd('/') + "/models");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

            using var response = await Http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) return result;

            var body = await response.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(body);

            if (!doc.RootElement.TryGetProperty("data", out var data)) return result;

            foreach (var item in data.EnumerateArray())
            {
                if (item.TryGetProperty("id", out var id) && id.GetString() is { Length: > 0 } name)
                {
                    result.Add(name);
                }
            }
        }
        catch (Exception ex)
        {
            LogService.Write("拉取模型列表失败: " + ex.Message);
        }

        return result;
    }

    /// <summary>用指定参数发一次最小请求，用于设置页的「测试连接」。</summary>
    public static async Task<string> TestAsync(
        string baseUrl,
        string apiKey,
        string model,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(baseUrl)) throw new LlmException(LlmErrorKind.Unknown, "API 地址为空。");
        if (string.IsNullOrWhiteSpace(apiKey)) throw new LlmException(LlmErrorKind.Auth, "API Key 为空。");
        if (string.IsNullOrWhiteSpace(model)) throw new LlmException(LlmErrorKind.Unknown, "模型名为空。");

        var payload = new JsonObject
        {
            ["model"] = model,
            ["stream"] = false,
            ["max_tokens"] = 8,
            ["messages"] = new JsonArray
            {
                new JsonObject { ["role"] = "user", ["content"] = "ping" },
            },
        }.ToJsonString(JsonOptions);

        using var response = await SendAsync(baseUrl.TrimEnd('/'), apiKey, payload, model, ct);
        var body = await response.Content.ReadAsStringAsync(ct);

        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("choices", out var choices) && choices.GetArrayLength() > 0)
            {
                return "连接正常，模型可用。";
            }

            if (doc.RootElement.TryGetProperty("error", out var err))
            {
                throw new LlmException(LlmErrorKind.Server, "返回错误：" + ReadError(err));
            }
        }
        catch (JsonException)
        {
            // 有些兼容接口返回结构不同，只要 HTTP 200 就认为连通。
        }

        return "连接正常。";
    }

    private static string ReadError(JsonElement err)
    {
        if (err.ValueKind == JsonValueKind.Object)
        {
            if (err.TryGetProperty("message", out var msg)) return msg.GetString() ?? "";
            return err.ToString();
        }

        return err.ToString();
    }

    private static string Shorten(string value, int max) =>
        value.Length <= max ? value : value[..max] + "…";
}
