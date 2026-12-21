using Mochi.Core.Domain;

namespace Mochi.Core.Providers;

public sealed record ProviderPreset(
    string Id,
    string DisplayName,
    ProviderKind Kind,
    string BaseUrl,
    string DefaultModel,
    bool RequiresApiKey = true,
    string ApiKeyPlaceholder = "输入 API Key")
{
    public override string ToString() => DisplayName;
}

public static class ProviderPresets
{
    public static readonly IReadOnlyList<ProviderPreset> All =
    [
        new("openai", "OpenAI", ProviderKind.OpenAICompatible, "https://api.openai.com/v1", "gpt-4o-mini", ApiKeyPlaceholder: "sk-..."),
        new("deepseek", "DeepSeek", ProviderKind.OpenAICompatible, "https://api.deepseek.com/v1", "deepseek-chat", ApiKeyPlaceholder: "sk-..."),
        new("anthropic", "Anthropic Claude", ProviderKind.Anthropic, "https://api.anthropic.com", "claude-sonnet-4-20250514", ApiKeyPlaceholder: "sk-ant-..."),
        new("gemini", "Google Gemini", ProviderKind.Gemini, "https://generativelanguage.googleapis.com", "gemini-2.5-flash", ApiKeyPlaceholder: "AIza..."),
        new("siliconflow-cn", "硅基流动 (SiliconFlow)", ProviderKind.OpenAICompatible, "https://api.siliconflow.cn/v1", "Qwen/Qwen2.5-72B-Instruct", ApiKeyPlaceholder: "sk-..."),
        new("dashscope-cn", "通义千问 (阿里云百炼)", ProviderKind.OpenAICompatible, "https://dashscope.aliyuncs.com/compatible-mode/v1", "qwen-plus", ApiKeyPlaceholder: "sk-..."),
        new("zhipu-cn", "智谱 GLM", ProviderKind.OpenAICompatible, "https://open.bigmodel.cn/api/paas/v4", "glm-4-flash", ApiKeyPlaceholder: "输入智谱 API Key"),
        new("moonshot-cn", "Moonshot (Kimi)", ProviderKind.OpenAICompatible, "https://api.moonshot.cn/v1", "moonshot-v1-8k", ApiKeyPlaceholder: "sk-..."),
        new("openrouter", "OpenRouter", ProviderKind.OpenAICompatible, "https://openrouter.ai/api/v1", "openai/gpt-4o-mini", ApiKeyPlaceholder: "sk-or-..."),
        new("xai", "xAI (Grok)", ProviderKind.OpenAICompatible, "https://api.x.ai/v1", "grok-3-mini", ApiKeyPlaceholder: "xai-..."),
        new("ollama", "Ollama 本地", ProviderKind.Ollama, "http://localhost:11434", "llama3.2", RequiresApiKey: false, ApiKeyPlaceholder: "本地 Ollama 无需 API Key"),
    ];

    public static ProviderPreset? Match(ProviderKind kind, string? baseUrl)
    {
        var normalized = NormalizeUrl(baseUrl);
        foreach (var preset in All)
        {
            if (preset.Kind != kind)
            {
                continue;
            }

            if (string.Equals(NormalizeUrl(preset.BaseUrl), normalized, StringComparison.OrdinalIgnoreCase))
            {
                return preset;
            }

            // 兼容官方默认值留空保存的 Anthropic / Gemini 配置。
            if (normalized.Length == 0 && preset.Kind is ProviderKind.Anthropic or ProviderKind.Gemini)
            {
                return preset;
            }
        }

        return null;
    }

    public static string NormalizeUrl(string? url) => (url ?? "").Trim().TrimEnd('/');
}
