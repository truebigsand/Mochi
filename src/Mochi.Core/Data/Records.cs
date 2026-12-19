namespace Mochi.Core.Data;

public sealed record WorkspaceRecord(string Id, string Name, string RootPath, long CreatedAt);

public sealed class SessionRecord
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public SessionOrigin Origin { get; set; }
    public string? WorkspaceId { get; set; }
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }
    public string? LastModelProfileId { get; set; }
    public bool Pinned { get; set; }
}

public sealed class MessageBlock
{
    public string Kind { get; set; } = "";
    public string? Text { get; set; }
    public string? CallId { get; set; }
    public string? ToolName { get; set; }
    public string? ArgsJson { get; set; }
    public string? Result { get; set; }
    public bool? IsError { get; set; }
    public string? RequestId { get; set; }
    public string? Decision { get; set; }
    public string? Scope { get; set; }
    public string? Reason { get; set; }
    public string? Status { get; set; }
    public string? CardJson { get; set; }
    public string? AttachmentId { get; set; }
    public string? FileName { get; set; }
    public string? MediaType { get; set; }
    public string? ErrorMessage { get; set; }
    public string? RefKind { get; set; }
    public string? RefId { get; set; }
}

public sealed class MessageRecord
{
    public string Id { get; set; } = "";
    public string SessionId { get; set; } = "";
    public int Seq { get; set; }
    public MessageRole Role { get; set; }
    public List<MessageBlock> Blocks { get; set; } = [];
    public MessageStatus Status { get; set; }
    public long CreatedAt { get; set; }
    public string? ModelProfileId { get; set; }
    public string? MetaJson { get; set; }
}

public sealed record TurnRecord(string Id, string SessionId, int UserMessageSeq, long CompletedAt, string SnapshotJson);

public sealed class PendingApprovalRecord
{
    public string Id { get; set; } = "";
    public string SessionId { get; set; } = "";
    public string MessageId { get; set; } = "";
    public string RequestId { get; set; } = "";
    public string ToolName { get; set; } = "";
    public string ArgsJson { get; set; } = "";
    public string RequestJson { get; set; } = "";
    public AgentMode Mode { get; set; }
    public ApprovalDecision? Decision { get; set; }
    public ApprovalScope? Scope { get; set; }
    public string? Reason { get; set; }
    public long CreatedAt { get; set; }
    public long? DecidedAt { get; set; }
}

public sealed class ProviderProfile
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public ProviderKind Kind { get; set; }
    public string BaseUrl { get; set; } = "";
    public string ApiKeyProtected { get; set; } = "";
    public string Model { get; set; } = "";
    public string? ExtraJson { get; set; }
    public bool HostedSearch { get; set; }
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }

    public override string ToString() => string.IsNullOrEmpty(Model) ? Name : $"{Name} · {Model}";
}

public sealed record FragmentRecord(string Id, FragmentSource Source, string Text, string? FileRef, string? Tags, long CreatedAt, long UpdatedAt);

public sealed record NoteRecord(string Id, string Title, string ContentMd, string? Tags, string? SourceSessionId, long CreatedAt, long UpdatedAt);

public sealed record TodoRecord(string Id, string Title, string? Notes, string Status, long? DueDate, string? Tags, string? SourceSessionId, long CreatedAt, long? CompletedAt);

public sealed record AgentTemplateRecord(string Id, string Name, string Description, string Instructions, string ToolCategories, string? ModelProfileId, long CreatedAt, long UpdatedAt);

public sealed record SlashCommandRecord(string Id, string Name, string Description, string Prompt, bool Builtin, long CreatedAt, long UpdatedAt);

public sealed record McpServerRecord(string Id, string Name, string Transport, string? Command, string? ArgsJson, string? Url, string? HeadersProtectedJson, string? EnvProtectedJson, bool Enabled, string? AutoAllowToolsJson, long CreatedAt);

public sealed record SubagentTaskRecord(string Id, string SessionId, string TemplateName, string Task, string Status, string? Result, long CreatedAt, long? CompletedAt);