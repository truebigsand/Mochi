using Mochi.Core.Domain;

namespace Mochi.App.Common;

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
        parts.Add(FormatVirtualKey(virtualKey));
        return string.Join(" + ", parts);
    }

    public static string FormatVirtualKey(uint virtualKey) => virtualKey switch
    {
        >= 0x41 and <= 0x5A => ((char)virtualKey).ToString(),
        >= 0x30 and <= 0x39 => ((char)virtualKey).ToString(),
        >= 0x70 and <= 0x7B => $"F{virtualKey - 0x6F}",
        >= 0x60 and <= 0x69 => $"Num{virtualKey - 0x60}",
        0x20 => "Space",
        0x09 => "Tab",
        0x0D => "Enter",
        0x1B => "Esc",
        0x08 => "Backspace",
        0x2D => "Insert",
        0x2E => "Delete",
        0x24 => "Home",
        0x23 => "End",
        0x21 => "PageUp",
        0x22 => "PageDown",
        0x25 => "Left",
        0x26 => "Up",
        0x27 => "Right",
        0x28 => "Down",
        0xBA => ";",
        0xBB => "=",
        0xBC => ",",
        0xBD => "-",
        0xBE => ".",
        0xBF => "/",
        0xC0 => "`",
        0xDB => "[",
        0xDC => "\\",
        0xDD => "]",
        0xDE => "'",
        _ => $"VK_{virtualKey:X2}",
    };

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

    public static string SanitizeFileName(string rawName, string fallback = "export")
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string((rawName ?? "").Trim().Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray()).Trim(' ', '.');
        return cleaned.Length == 0 ? fallback : cleaned;
    }

    public static IReadOnlyList<string> SplitTags(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        return raw
            .Split([',', '，', ';', '；', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(t => t.TrimStart('#').Trim())
            .Where(t => t.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static string? NormalizeTags(string? raw)
    {
        var tags = SplitTags(raw);
        return tags.Count == 0 ? null : string.Join(", ", tags);
    }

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
