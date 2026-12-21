using Microsoft.Agents.AI;
using Microsoft.Extensions.Logging;
using Mochi.Core.Domain;
using Mochi.Core.Security;
using Mochi.Core.Storage.Repositories;
using Mochi.Core.Tools;
using Mochi.Core.Mcp;

namespace Mochi.Core.Sessions;

public sealed class AgentBuildContext
{
    public required string ConversationId { get; init; }
    public required AppMode Mode { get; init; }
    public required ProviderProfile Profile { get; init; }
    public required string ApiKey { get; init; }
    public required PathGuard PathGuard { get; init; }
    public required ToolPolicyEngine ToolPolicies { get; init; }
    public required IReadOnlySet<string> EnabledToolGroups { get; init; }
    public required CaptureRepository Captures { get; init; }
    public required NoteRepository Notes { get; init; }
    public required TodoRepository Todos { get; init; }
    public required ConversationRepository Conversations { get; init; }
    public required IClipboardService Clipboard { get; init; }
    public required SecretBox Secrets { get; init; }
    public SearchConfig? SearchConfig { get; init; }
    public McpHost? Mcp { get; init; }
    public IReadOnlyList<AgentTemplate> Templates { get; init; } = [];
    public IReadOnlyDictionary<string, (ProviderProfile Profile, string ApiKey)> ProviderOverrides { get; init; } =
        new Dictionary<string, (ProviderProfile, string)>(StringComparer.Ordinal);
    public IReadOnlyList<string> SkillDirectories { get; init; } = [];
    public IReadOnlySet<string>? SessionAllowTools { get; init; }
    public TodoProvider? TodoProvider { get; init; }
    public AgentModeProvider? ModeProvider { get; init; }
    public Func<string, string, CancellationToken, Task<string>>? RequestCardAsync { get; init; }
    public Action<string>? NotifyDataChanged { get; init; }
    public Action<IDisposable>? RegisterDisposable { get; init; }
    public ILogger? Logger { get; init; }
}
