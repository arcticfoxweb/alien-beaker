using System.Text.Json;
using System.Text.Json.Serialization;

namespace AlienBeaker.Desktop.AI;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AiProviderKind
{
    BuiltInLocal,
    LocalServer,
    CloudApi,
    ExternalMcp,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CloudApiPreset
{
    OpenRouter,
    OpenAI,
    Anthropic,
    Gemini,
    Custom,
}

public sealed class AiSettings
{
    public AiProviderKind Provider { get; set; } = AiProviderKind.BuiltInLocal;

    // Mode 0: Bundled llama-server (runs 100% locally on 127.0.0.1 with safe laptop CPU/RAM caps)
    public string BuiltInModelId { get; set; } = "alien-coder-1.5b";
    public string CustomGgufPath { get; set; } = string.Empty;
    public int CpuThreads { get; set; } = Math.Clamp(Environment.ProcessorCount / 2, 2, 6);
    public int ContextSize { get; set; } = 4096;

    // Mode 1: Local Server (Ollama / LM Studio / llama.cpp on 127.0.0.1)
    public string LocalServerUrl { get; set; } = "http://127.0.0.1:11434";
    public string LocalServerModel { get; set; } = "qwen2.5-coder:7b";

    // Mode 2: Cloud API (Bring Your Own Key — zero local RAM/CPU)
    public CloudApiPreset CloudPreset { get; set; } = CloudApiPreset.OpenRouter;
    public string CloudEndpointUrl { get; set; } = "https://openrouter.ai/api/v1/chat/completions";
    public string CloudApiKey { get; set; } = string.Empty;
    public string CloudModel { get; set; } = "qwen/qwen-2.5-coder-32b-instruct";

    public static string ConfigFilePath
    {
        get
        {
            var baseDir = OperatingSystem.IsWindows()
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AlienBrowser")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "alien-browser");
            return Path.Combine(baseDir, "ai_settings.json");
        }
    }

    public static AiSettings Load()
    {
        try
        {
            var path = ConfigFilePath;
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                var parsed = JsonSerializer.Deserialize<AiSettings>(json);
                if (parsed is not null)
                {
                    parsed.CpuThreads = Math.Clamp(parsed.CpuThreads <= 0 ? 4 : parsed.CpuThreads, 1, Math.Max(2, Environment.ProcessorCount));
                    parsed.ContextSize = Math.Clamp(parsed.ContextSize <= 0 ? 4096 : parsed.ContextSize, 1024, 16384);
                    return parsed;
                }
            }
        }
        catch
        {
            // Fall back cleanly to safe defaults if user config is corrupted
        }
        return new AiSettings();
    }

    public void Save()
    {
        try
        {
            var path = ConfigFilePath;
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(path, json);
        }
        catch
        {
            // Non-fatal in read-only environments
        }
    }

    public static (string Endpoint, string DefaultModel) GetCloudPresetDefaults(CloudApiPreset preset) => preset switch
    {
        CloudApiPreset.OpenRouter => ("https://openrouter.ai/api/v1/chat/completions", "qwen/qwen-2.5-coder-32b-instruct"),
        CloudApiPreset.OpenAI => ("https://api.openai.com/v1/chat/completions", "gpt-4o-mini"),
        CloudApiPreset.Anthropic => ("https://api.anthropic.com/v1/messages", "claude-3-5-sonnet-latest"),
        CloudApiPreset.Gemini => ("https://generativelanguage.googleapis.com/v1beta/openai/chat/completions", "gemini-2.5-flash"),
        _ => ("https://openrouter.ai/api/v1/chat/completions", "qwen/qwen-2.5-coder-32b-instruct"),
    };
}
