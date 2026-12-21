namespace Mochi.Core.Domain;

public enum AppMode
{
    Daily,
    Work,
}

public enum ConversationOrigin
{
    Main,
    Overlay,
}

public enum MessageRole
{
    User,
    Assistant,
}

public enum MessageStatus
{
    Streaming,
    WaitingApproval,
    Complete,
    Interrupted,
    Failed,
}

public enum BlockKind
{
    Text,
    ToolCall,
    ToolResult,
    ApprovalRequest,
    Card,
    Reference,
    Attachment,
    Error,
}

public enum ApprovalDecision
{
    Approved,
    Denied,
}

public enum ApprovalScope
{
    Once,
    Session,
    Always,
}

public enum ToolRisk
{
    Low,
    Medium,
    High,
}

public enum ToolPolicy
{
    Allow,
    Ask,
    Deny,
}

public enum ToolCategory
{
    Data,
    Files,
    Shell,
    Git,
    Web,
    Mcp,
    Ui,
}

public enum ProviderKind
{
    OpenAICompatible,
    AzureOpenAI,
    Anthropic,
    Gemini,
    Ollama,
}

public enum CaptureSource
{
    Manual,
    Clipboard,
    Drop,
    Overlay,
    Agent,
}

public enum ThemePalette
{
    Neutral,
    Mochi,
    Fluent,
}

public enum ThemeMode
{
    System,
    Light,
    Dark,
}

public static class TodoStatuses
{
    public const string Open = "open";
    public const string Done = "done";
}

public static class ToolGroups
{
    public const string Data = "data";
    public const string Files = "files";
    public const string Shell = "shell";
    public const string Git = "git";
    public const string Web = "web";
    public const string Mcp = "mcp";

    public static readonly IReadOnlyList<(string Key, string Label, bool WorkOnly)> All =
    [
        (Data, "应用数据", false),
        (Files, "文件读写", false),
        (Shell, "Shell 命令", false),
        (Git, "Git 操作", true),
        (Web, "联网与抓取", false),
        (Mcp, "MCP 扩展", true),
    ];

    public static HashSet<string> DefaultFor(AppMode mode)
        => mode == AppMode.Work
            ? [Data, Files, Shell, Git, Web, Mcp]
            : [Data, Files, Shell, Web];
}
