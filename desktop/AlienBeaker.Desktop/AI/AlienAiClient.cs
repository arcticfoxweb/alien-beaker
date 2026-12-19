using System.Net;
using System.Net.Http.Headers;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AlienBeaker.Desktop.AI;

public sealed record AiChatTurn(string Role, string Content);

public sealed record AiReply(
    string ChatMessage,
    string? AlienCode,
    string ProviderLabel,
    bool UsedRealLlm);

public sealed record ModelDownloadProgress(long BytesReceived, long? TotalBytes, string StatusText)
{
    public double Percent => TotalBytes is > 0 ? Math.Clamp((double)BytesReceived * 100.0 / TotalBytes.Value, 0, 100) : 0;
}

/// <summary>
/// Isolated host-only AI client for the Alien Browser AI Builder sidebar.
/// Strictly separated from the zero-network guest WASM sandbox:
///   - BuiltInLocal & LocalServer modes enforce loopback-only (127.0.0.1 / localhost).
///   - Built-in model downloads enforce pinned HTTPS URLs + SHA-256 checksum verification.
///   - CloudApi mode ONLY calls the explicit HTTPS endpoint & API key configured by the user.
/// </summary>
public sealed partial class AlienAiClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly HttpClient _downloadHttp;
    private bool _disposed;

    [GeneratedRegex(@"```(?:alien|lisp|aln)?\s*\r?\n([\s\S]*?)```", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CodeFenceRegex();

    [GeneratedRegex(@"\(export-c\s+""render_aml""\s+([A-Za-z0-9_\-]+)\s+\((?:[^()]|\([^()]*\))*\)\s*->\s*i(?:32|64)\)", RegexOptions.CultureInvariant)]
    private static partial Regex ExportRenderRegex();

    [GeneratedRegex(@"\(export-c\s+""add_i32""\s+([A-Za-z0-9_\-]+)\s+\((?:[^()]|\([^()]*\))*\)\s*->\s*i(?:32|64)\)", RegexOptions.CultureInvariant)]
    private static partial Regex ExportAddRegex();

    /// <summary>
    /// Ensures generated Alien guest apps match the exact wasm32-web host ABI (`i32` length/cap/return)
    /// even if a compact local or cloud LLM slips `i64` into the `(export-c "render_aml" ...)` boilerplate.
    /// </summary>
    public static string NormalizeExportAbi(string alienCode)
    {
        var code = ExportRenderRegex().Replace(
            alienCode,
            "(export-c \"render_aml\" $1 ((in-ptr c-ptr) (in-len i32) (out-buf c-ptr) (out-cap i32)) -> i32)");
        code = ExportAddRegex().Replace(
            code,
            "(export-c \"add_i32\" $1 ((a i32) (b i32)) -> i32)");
        return code;
    }

    public AlienAiClient()
    {
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(180) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("AlienBrowser/0.4.0");
        _downloadHttp = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        _downloadHttp.DefaultRequestHeaders.UserAgent.ParseAdd("AlienBrowser/0.4.0");
    }

    public static void EnsureLoopbackOnly(string rawUrl)
    {
        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri))
            throw new SecurityException($"Invalid local server URL: '{rawUrl}'.");
        if (uri.Scheme is not ("http" or "https"))
            throw new SecurityException($"Unsupported local server scheme: '{uri.Scheme}'.");

        var host = uri.Host;
        var isLocalName = string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase);
        var isLoopbackIp = IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip);
        if (!isLocalName && !isLoopbackIp)
        {
            throw new SecurityException(
                $"Local AI server refused non-loopback host '{host}'. Only 127.0.0.1 / localhost is allowed in Local mode.");
        }
    }

    public static void EnsurePinnedModelUrl(string rawUrl)
    {
        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase)
            || !rawUrl.StartsWith(ModelCatalog.PinnedReleaseBase, StringComparison.Ordinal))
        {
            throw new SecurityException(
                $"Refused unpinned model download URL '{rawUrl}'. Models may only download from pinned Alien Browser releases.");
        }
    }

    public async Task<bool> ProbeLlamaHealthAsync(string baseUrl, CancellationToken ct = default)
    {
        EnsureLoopbackOnly(baseUrl);
        try
        {
            using var resp = await _http.GetAsync($"{baseUrl.TrimEnd('/')}/health", ct);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    public async Task<List<string>> DiscoverLocalModelsAsync(string baseUrl, CancellationToken ct = default)
    {
        var url = (baseUrl ?? string.Empty).Trim().TrimEnd('/');
        EnsureLoopbackOnly(url);
        var found = new List<string>();

        // 1. Try Ollama /api/tags
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(3));
            using var resp = await _http.GetAsync($"{url}/api/tags", cts.Token);
            if (resp.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
                if (doc.RootElement.TryGetProperty("models", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var m in arr.EnumerateArray())
                    {
                        if (m.TryGetProperty("name", out var nm) && nm.GetString() is { Length: > 0 } s)
                            found.Add(s);
                    }
                }
            }
        }
        catch { /* try OpenAI /v1/models next */ }

        if (found.Count > 0) return found;

        // 2. Try OpenAI-compatible /v1/models (LM Studio, llama-server, vLLM, etc.)
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(3));
            using var resp = await _http.GetAsync($"{url}/v1/models", cts.Token);
            if (resp.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
                if (doc.RootElement.TryGetProperty("data", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var m in arr.EnumerateArray())
                    {
                        if (m.TryGetProperty("id", out var id) && id.GetString() is { Length: > 0 } s)
                            found.Add(s);
                    }
                }
            }
        }
        catch { /* server offline */ }

        return found;
    }

    public async Task<string> DownloadBuiltInModelAsync(
        BuiltInModelEntry entry,
        IProgress<ModelDownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        EnsurePinnedModelUrl(entry.DownloadUrl);

        var dir = ModelCatalog.UserModelsDirectory;
        Directory.CreateDirectory(dir);
        var finalPath = Path.Combine(dir, entry.FileName);
        var partPath = finalPath + ".part";

        progress?.Report(new ModelDownloadProgress(0, null, $"Connecting to download {entry.DisplayName}..."));

        using var resp = await _downloadHttp.GetAsync(entry.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        var total = resp.Content.Headers.ContentLength;

        await using var src = await resp.Content.ReadAsStreamAsync(ct);
        await using var dst = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024, useAsync: true);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        var buf = new byte[128 * 1024];
        long received = 0;
        var lastReport = DateTime.UtcNow;

        while (true)
        {
            var n = await src.ReadAsync(buf, ct);
            if (n <= 0) break;
            await dst.WriteAsync(buf.AsMemory(0, n), ct);
            sha.AppendData(buf, 0, n);
            received += n;

            var now = DateTime.UtcNow;
            if ((now - lastReport).TotalMilliseconds >= 200 || (total is > 0 && received >= total.Value))
            {
                lastReport = now;
                var mbDone = received / (1024.0 * 1024.0);
                var status = total is > 0
                    ? $"Downloading {entry.DisplayName}: {mbDone:F0} / {total.Value / (1024.0 * 1024.0):F0} MB ({received * 100.0 / total.Value:F0}%)"
                    : $"Downloading {entry.DisplayName}: {mbDone:F0} MB";
                progress?.Report(new ModelDownloadProgress(received, total, status));
            }
        }

        await dst.FlushAsync(ct);
        dst.Close();

        var actualHex = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(entry.ExpectedSha256)
            && !string.Equals(actualHex, entry.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
        {
            try { File.Delete(partPath); } catch { }
            throw new SecurityException(
                $"SHA-256 verification failed for {entry.FileName}! Expected {entry.ExpectedSha256[..12]}.., got {actualHex[..12]}..");
        }

        if (File.Exists(finalPath)) File.Delete(finalPath);
        File.Move(partPath, finalPath);
        progress?.Report(new ModelDownloadProgress(received, received, $"{entry.DisplayName} verified & ready!"));
        return finalPath;
    }

    public static string BuildSystemPrompt(string cheatsheet)
    {
        return
            "You are Alien AI, the built-in assistant inside Alien Browser (a private peer-to-peer I2P browser " +
            "where every page is a sandboxed WebAssembly app written in Alien).\n" +
            "RULES:\n" +
            "1. If the user is just chatting, greeting you, or asking a question (e.g. 'yo', 'what does this do?', " +
            "'how does privacy work?'), answer concisely in friendly plain English and DO NOT output any code block.\n" +
            "2. If the user asks you to build, create, modify, or fix an app, reply with ONE short friendly sentence " +
            "followed by ONE complete, self-contained, zero-import Alien program inside a single ```alien code block.\n" +
            "3. Every Alien app MUST export `add_i32` and `render_aml`, use `(def main () -> i64 0)`, contain ZERO " +
            "HTML/JS/CSS or `(extern-c ...)` imports, and emit valid `(aml 1 (head ...) (view (page ...)))` markup.\n" +
            "4. Allowed AML view tags ONLY: page, box, vstack, hstack, h1, h2, h3, p, btn, input.\n\n" +
            cheatsheet.Trim();
    }

    public async Task<AiReply> ChatAsync(
        AiSettings settings,
        string? activeLocalBaseUrl,
        IReadOnlyList<AiChatTurn> recentTurns,
        string systemPrompt,
        CancellationToken ct = default)
    {
        if (settings.Provider == AiProviderKind.BuiltInLocal)
        {
            if (string.IsNullOrWhiteSpace(activeLocalBaseUrl))
                throw new InvalidOperationException("Built-in local AI server is not started.");
            EnsureLoopbackOnly(activeLocalBaseUrl);
            var url = $"{activeLocalBaseUrl.TrimEnd('/')}/v1/chat/completions";
            var raw = await CallOpenAiCompatibleAsync(url, apiKey: null, model: settings.BuiltInModelId, systemPrompt, recentTurns, isAnthropic: false, ct);
            return ParseAssistantReply(raw, $"Local · {ModelCatalog.GetById(settings.BuiltInModelId).DisplayName}");
        }

        if (settings.Provider == AiProviderKind.LocalServer)
        {
            var baseUrl = (settings.LocalServerUrl ?? string.Empty).Trim().TrimEnd('/');
            EnsureLoopbackOnly(baseUrl);
            var url = baseUrl.EndsWith("/v1/chat/completions", StringComparison.OrdinalIgnoreCase)
                ? baseUrl
                : $"{baseUrl}/v1/chat/completions";
            var model = string.IsNullOrWhiteSpace(settings.LocalServerModel) ? "qwen2.5-coder:7b" : settings.LocalServerModel.Trim();
            var raw = await CallOpenAiCompatibleAsync(url, apiKey: null, model, systemPrompt, recentTurns, isAnthropic: false, ct);
            return ParseAssistantReply(raw, $"Local Server · {model}");
        }

        if (settings.Provider == AiProviderKind.CloudApi)
        {
            var endpoint = (settings.CloudEndpointUrl ?? string.Empty).Trim();
            var key = (settings.CloudApiKey ?? string.Empty).Trim();
            var model = (settings.CloudModel ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(endpoint) || string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(model))
                throw new InvalidOperationException("Enter your API Endpoint, API Key, and Model in SWITCH MODEL first.");
            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var u) || u.Scheme != "https")
                throw new SecurityException("Cloud API endpoint must use HTTPS.");

            var isAnthropic = settings.CloudPreset == CloudApiPreset.Anthropic
                || endpoint.Contains("anthropic.com", StringComparison.OrdinalIgnoreCase);
            var raw = await CallOpenAiCompatibleAsync(endpoint, key, model, systemPrompt, recentTurns, isAnthropic, ct);
            return ParseAssistantReply(raw, $"{settings.CloudPreset} · {model}");
        }

        throw new InvalidOperationException("Switch to Built-in Local, Local Server, or Cloud API to chat here, or use CONNECT AI for MCP.");
    }

    private async Task<string> CallOpenAiCompatibleAsync(
        string endpointUrl,
        string? apiKey,
        string model,
        string systemPrompt,
        IReadOnlyList<AiChatTurn> recentTurns,
        bool isAnthropic,
        CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, endpointUrl);

        if (isAnthropic)
        {
            if (!string.IsNullOrWhiteSpace(apiKey))
                req.Headers.Add("x-api-key", apiKey);
            req.Headers.Add("anthropic-version", "2023-06-01");

            var msgs = recentTurns.Select(t => new { role = t.Role == "user" ? "user" : "assistant", content = t.Content }).ToList();
            var payload = new
            {
                model,
                max_tokens = 1400,
                temperature = 0.25,
                system = systemPrompt,
                messages = msgs,
            };
            req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(apiKey))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

            var msgs = new List<object> { new { role = "system", content = systemPrompt } };
            foreach (var t in recentTurns)
                msgs.Add(new { role = t.Role == "user" ? "user" : "assistant", content = t.Content });

            var payload = new
            {
                model,
                temperature = 0.2,
                max_tokens = 768,
                stream = false,
                messages = msgs,
            };
            req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        }

        using var resp = await _http.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            var snippet = body.Length > 260 ? body[..260] : body;
            throw new InvalidOperationException($"LLM HTTP {(int)resp.StatusCode}: {snippet}");
        }

        using var doc = JsonDocument.Parse(body);
        if (isAnthropic)
        {
            if (doc.RootElement.TryGetProperty("content", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                var sb = new StringBuilder();
                foreach (var block in arr.EnumerateArray())
                {
                    if (block.TryGetProperty("text", out var txt))
                        sb.Append(txt.GetString());
                }
                return sb.ToString().Trim();
            }
        }
        else if (doc.RootElement.TryGetProperty("choices", out var choices)
                 && choices.ValueKind == JsonValueKind.Array
                 && choices.GetArrayLength() > 0)
        {
            var msg = choices[0].GetProperty("message").GetProperty("content").GetString();
            return (msg ?? string.Empty).Trim();
        }

        throw new InvalidOperationException("Unexpected LLM response format.");
    }

    public static AiReply ParseAssistantReply(string rawContent, string providerLabel)
    {
        var text = (rawContent ?? string.Empty).Trim();
        var match = CodeFenceRegex().Match(text);
        if (match.Success)
        {
            var code = NormalizeExportAbi(match.Groups[1].Value.Trim());
            var prose = CodeFenceRegex().Replace(text, "").Trim();
            if (string.IsNullOrWhiteSpace(prose))
                prose = "Generated updated Alien app — compiling and loading live now.";
            return new AiReply(prose, code, providerLabel, UsedRealLlm: true);
        }

        // Fallback if model emitted raw Alien code without fences
        var defIdx = text.IndexOf("(def app-", StringComparison.Ordinal);
        if (defIdx >= 0 && text.Contains("(export-c \"render_aml\"", StringComparison.Ordinal))
        {
            var prose = text[..defIdx].Trim();
            var code = NormalizeExportAbi(text[defIdx..].Trim());
            if (string.IsNullOrWhiteSpace(prose))
                prose = "Generated updated Alien app — compiling and loading live now.";
            return new AiReply(prose, code, providerLabel, UsedRealLlm: true);
        }

        return new AiReply(text, AlienCode: null, providerLabel, UsedRealLlm: true);
    }

    /// <summary>
    /// Honest plain-English conversational fallback when the user hasn't downloaded a built-in model
    /// or connected Ollama / an API key yet — NEVER blindly overwrites their page!
    /// </summary>
    public static string BuildNoModelConfiguredReply(string userPrompt, AiSettings settings)
    {
        var low = (userPrompt ?? string.Empty).Trim().ToLowerInvariant();
        if (low is "yo" or "hi" or "hey" or "hello" or "sup" or "whats up" or "what's up")
        {
            return "Hey! No AI model is loaded yet — click GET 1.5B AI above to download our fast built-in laptop coder (~940 MB, runs 100% offline), or click SWITCH MODEL to connect Ollama, LM Studio, or an API key. You can also try the offline Quick Starters below right now.";
        }
        if (low.Contains("what does this") || low.Contains("dafuq") || low.Contains("wtf") || low.Contains("help") || low.Contains("how does"))
        {
            return "Alien Browser is a private peer-to-peer I2P browser where every page is a tiny sandboxed app you can clone and rebuild. Right now no AI model is active — click GET 1.5B AI above (fast local download), click SWITCH MODEL to connect Ollama / your own API key, or use CONNECT AI to plug in Claude Code / Cursor.";
        }
        return $"I need a real AI model to build \"{userPrompt}\" from scratch! Click GET 1.5B AI above to download our built-in offline coder (~940 MB, fast on any laptop), click SWITCH MODEL to connect Ollama / an API key, or click one of the offline Quick Starters below.";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _http.Dispose();
        _downloadHttp.Dispose();
    }
}
