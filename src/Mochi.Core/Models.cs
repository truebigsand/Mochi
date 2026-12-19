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

public static class BlockKind
{
    public const string Text = "text";
    public const string ToolCall = "tool_call";
    public const string ToolResult = "tool_result";
    public const string ApprovalRequest = "approval_request";
    public const string Card = "card";
    public const string Attachment = "attachment";
    public const string Error = "error";
}

public static class JsonDefaults
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}
