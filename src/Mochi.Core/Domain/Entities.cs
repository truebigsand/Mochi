using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mochi.Core.Domain;

public static class JsonDefaults
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };
}

public sealed record Workspace(string Id, string Name, string RootPath, long CreatedAt)
{
    public override string ToString() => Name;
}

public sealed class ProviderProfile
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public ProviderKind Kind { get; set; } = ProviderKind.OpenAICompatible;
    public string BaseUrl { get; set; } = "";
    public string Model { get; set; } = "";
    public string ApiKeyProtected { get; set; } = "";
    public bool HostedSearch { get; set; }
    public bool IsDefault { get; set; }
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }

    public override string ToString() => $"{Name} · {Model}";
}

public sealed record Conversation(
    string Id,
    string Title,
    AppMode Mode,
    ConversationOrigin Origin,
    string? WorkspaceId,
    string? ProviderId,
    bool Pinned,
    string? SnapshotJson,
    IReadOnlyList<string>? EnabledToolGroups,
    long CreatedAt,
    long UpdatedAt);

public sealed class MessageBlock
{
    public BlockKind Kind { get; set; }
    public string? Text { get; set; }
    public string? CallId { get; set; }
    public string? ToolName { get; set; }
    public string? ToolRisk { get; set; }
    public string? ArgsJson { get; set; }
    public string? Result { get; set; }
    public string? Status { get; set; }
    public bool? IsError { get; set; }
    public string? RequestId { get; set; }
    public string? Decision { get; set; }
    public string? Scope { get; set; }
    public string? Reason { get; set; }
    public string? CardJson { get; set; }
    public string? RefKind { get; set; }
    public string? RefId { get; set; }
    public string? AttachmentId { get; set; }
    public string? FileName { get; set; }
    public string? MediaType { get; set; }
    public string? StoredPath { get; set; }
    public string? ErrorMessage { get; set; }
}

public sealed record MessageEntry(
    string Id,
    string ConversationId,
    int Seq,
    MessageRole Role,
    MessageStatus Status,
    List<MessageBlock> Blocks,
    string? ProviderId,
    long CreatedAt);

public sealed record TurnSnapshot(
    string Id,
    string ConversationId,
    int UserSeq,
    string SnapshotJson,
    long CompletedAt);

public sealed record ApprovalEntry(
    string Id,
    string ConversationId,
    string MessageId,
    string RequestId,
    string ToolName,
    ToolRisk Risk,
    string ArgsJson,
    string RequestJson,
    AppMode Mode,
    string? Decision,
    string? Scope,
    string? Reason,
    long CreatedAt,
    long? DecidedAt);

public sealed record CaptureItem(
    string Id,
    CaptureSource Source,
    string Text,
    string? AttachmentPath,
    string? Tags,
    long CreatedAt,
    long UpdatedAt,
    string? AttachmentName = null,
    string? MediaType = null);

public sealed record NoteItem(
    string Id,
    string Title,
    string BodyMd,
    string? Tags,
    string? SourceConversationId,
    long CreatedAt,
    long UpdatedAt,
    string? AttachmentPath = null,
    string? AttachmentName = null,
    string? MediaType = null);

public sealed record TodoItemRecord(
    string Id,
    string Title,
    string? Details,
    string Status,
    long? DueAt,
    string? Tags,
    string? SourceConversationId,
    long CreatedAt,
    long? CompletedAt,
    string? AttachmentPath = null,
    string? AttachmentName = null,
    string? MediaType = null);

public sealed record SlashCommand(
    string Id,
    string Name,
    string Description,
    string Prompt,
    bool Builtin,
    long CreatedAt,
    long UpdatedAt);

public sealed record AgentTemplate(
    string Id,
    string Name,
    string Description,
    string Instructions,
    string? ProviderId,
    long CreatedAt,
    long UpdatedAt);

public sealed record McpServerRecord(
    string Id,
    string Name,
    string Transport,
    string? Command,
    string? ArgsJson,
    string? Url,
    string? HeadersProtectedJson,
    string? EnvProtectedJson,
    string? AutoAllowToolsJson,
    bool Enabled,
    long CreatedAt);

public sealed record McpConnectionConfig(
    string Id,
    string Name,
    string Transport,
    string? Command,
    IReadOnlyList<string> Args,
    string? Url,
    IReadOnlyDictionary<string, string> Headers,
    IReadOnlyDictionary<string, string> Env,
    bool Enabled,
    IReadOnlyList<string> AutoAllowTools,
    IReadOnlyList<string>? Warnings = null);

public sealed record McpImportEntry(
    string Name,
    string Transport,
    string? Command,
    List<string> Args,
    string? Url,
    Dictionary<string, string> Headers,
    Dictionary<string, string> Env,
    bool Enabled,
    List<string> AutoAllowTools);

public sealed record ToolDescriptor(
    string Name,
    string Description,
    ToolCategory Category,
    string GroupKey,
    ToolRisk Risk,
    ToolPolicy DefaultPolicy,
    bool Daily,
    bool Work,
    bool PathSensitive = false);

public sealed record MessageReference(string Kind, string Id, string Title);

public sealed record AttachmentInput(string Id, string FileName, string MediaType, string StoredPath);

public sealed class SearchConfig
{
    public string Provider { get; set; } = "tavily";
    public string ApiKeyProtected { get; set; } = "";
    public bool Enabled { get; set; }
}

public sealed record AuditEntry(
    string Kind,
    string ToolName,
    ToolRisk Risk,
    string Summary,
    string? Decision,
    string? Scope,
    bool IsError,
    long Timestamp);
