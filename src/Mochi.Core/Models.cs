using System.Text.Encodings.Web;
using System.Text.Json;

namespace Mochi.Core;

public enum AgentMode
{
    Daily,
    Work,
}

public enum SessionOrigin
{
    Daily,
    Work,
    Pet,
}

public enum MessageRole
{
    User,
    Assistant,
}

public enum MessageStatus
{
    Complete,
    Streaming,
    WaitingApproval,
    Interrupted,
    Failed,
}

public enum ToolPolicyKind
{
    Allow,
    Ask,
    Deny,
}

public enum ProviderKind
{
    OpenAICompatible,
    AzureOpenAI,
    Anthropic,
    Gemini,
    Ollama,
}

public enum ApprovalScope
{
    Once,
    Session,
    Always,
}

public enum ApprovalDecision
{
    Approved,
    Denied,
}

public enum FragmentSource
{
    Manual,
    Drop,
    Clipboard,
    Agent,
}

public sealed record MessageReference(string Kind, string Id, string Title);

public sealed record AttachmentInput(string Id, string FileName, string MediaType, string StoredPath);

public static class BlockKind
{
    public const string Text = "text";
    public const string ToolCall = "tool_call";
    public const string ToolResult = "tool_result";
    public const string ApprovalRequest = "approval_request";
    public const string Card = "card";
    public const string Attachment = "attachment";
    public const string Error = "error";
    public const string Reference = "reference";
}

public static class TodoStatuses
{
    public const string Open = "open";
    public const string Done = "done";
}

public sealed class SearchConfig
{
    public string Provider { get; set; } = "tavily";
    public string ApiKeyProtected { get; set; } = "";
    public bool Enabled { get; set; }
}

public static class JsonDefaults
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}