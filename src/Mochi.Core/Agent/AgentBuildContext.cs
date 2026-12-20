using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Mochi.Core.Data;
using Mochi.Core.Security;
using Mochi.Core.Tools;

namespace Mochi.Core.Agent;

public sealed record AgentBuildContext
{
    public required string SessionId { get; init; }
    public required AgentMode Mode { get; init; }
    public required ProviderProfile Profile { get; init; }
    public required string ApiKey { get; init; }
    public required string WorkingRoot { get; init; }
    public required string DataRoot { get; init; }
    public required ToolPolicyService ToolPolicies { get; init; }
    public required MochiDataStore Data { get; init; }
    public required SessionStore Sessions { get; init; }
    public required ClipboardService Clipboard { get; init; }
    public required PathPolicy PathPolicy { get; init; }
    public TodoProvider? TodoProvider { get; init; }
    public AgentModeProvider? ModeProvider { get; init; }
    public WebSearchService? WebSearch { get; init; }
    public IReadOnlyList<AIFunction> McpTools { get; init; } = [];
    public IReadOnlySet<string>? McpAutoAllowTools { get; init; }
    public IReadOnlyList<AgentTemplateRecord> Templates { get; init; } = [];
    public IReadOnlyList<string> SkillDirectories { get; init; } = [];
    public Func<string, string, CancellationToken, Task<string>>? RequestCard { get; init; }
    public Action<IDisposable>? RegisterDisposable { get; init; }
}
