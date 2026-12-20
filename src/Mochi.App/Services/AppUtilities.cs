using Mochi.Core.Domain;

namespace Mochi.App.Services;

public static class AppUtilities
{
    public static string FormatRelativeTime(long unixMs)
    {
        var time = DateTimeOffset.FromUnixTimeMilliseconds(unixMs).ToLocalTime();
        var now = DateTimeOffset.Now;
        var span = now - time;
        if (span.TotalMinutes < 1)
        {
            return "刚刚";
        }

        if (span.TotalMinutes < 60)
        {
            return $"{(int)span.TotalMinutes} 分钟前";
        }

        if (time.Date == now.Date)
        {
            return time.ToString("HH:mm");
        }

        if (time.Date == now.Date.AddDays(-1))
        {
            return "昨天 " + time.ToString("HH:mm");
        }

        return time.Year == now.Year ? time.ToString("MM-dd") : time.ToString("yyyy-MM-dd");
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} B";
        }

        if (bytes < 1024 * 1024)
        {
            return $"{bytes / 1024.0:0.0} KB";
        }

        return $"{bytes / (1024.0 * 1024.0):0.0} MB";
    }

    public static string FormatHotkey(uint modifiers, uint virtualKey)
    {
        var parts = new List<string>();
        if ((modifiers & 0x0002) != 0) parts.Add("Ctrl");
        if ((modifiers & 0x0001) != 0) parts.Add("Alt");
        if ((modifiers & 0x0004) != 0) parts.Add("Shift");
        if ((modifiers & 0x0008) != 0) parts.Add("Win");
        parts.Add(((char)virtualKey).ToString().ToUpperInvariant());
        return string.Join(" + ", parts);
    }

    public static string RiskLabel(ToolRisk risk) => risk switch
    {
        ToolRisk.Low => "低风险",
        ToolRisk.Medium => "中风险",
        ToolRisk.High => "高风险",
        _ => "中风险",
    };

    public static string RiskLabel(string? raw) => (raw ?? "").ToLowerInvariant() switch
    {
        "low" => "低风险",
        "high" => "高风险",
        _ => "中风险",
    };

    public static string CategoryLabel(ToolCategory category) => category switch
    {
        ToolCategory.Data => "应用数据",
        ToolCategory.Files => "文件",
        ToolCategory.Shell => "Shell",
        ToolCategory.Git => "Git",
        ToolCategory.Web => "联网",
        ToolCategory.Mcp => "MCP",
        ToolCategory.Ui => "交互",
        _ => "其他",
    };

    public static string PolicyLabel(ToolPolicy policy) => policy switch
    {
        ToolPolicy.Allow => "自动允许",
        ToolPolicy.Ask => "每次询问",
        ToolPolicy.Deny => "禁止调用",
        _ => "每次询问",
    };

    public static string CaptureSourceLabel(CaptureSource source) => source switch
    {
        CaptureSource.Clipboard => "剪贴板",
        CaptureSource.Drop => "拖入",
        CaptureSource.Overlay => "悬浮窗",
        CaptureSource.Agent => "助手",
        _ => "手动",
    };

    public static string ProviderKindLabel(ProviderKind kind) => kind switch
    {
        ProviderKind.OpenAICompatible => "OpenAI 兼容",
        ProviderKind.AzureOpenAI => "Azure OpenAI",
        ProviderKind.Anthropic => "Anthropic",
        ProviderKind.Gemini => "Gemini",
        ProviderKind.Ollama => "Ollama 本地",
        _ => kind.ToString(),
    };
}
