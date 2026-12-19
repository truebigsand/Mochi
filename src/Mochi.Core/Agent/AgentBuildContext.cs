using Microsoft.Agents.AI;
using Mochi.Core.Data;
using Mochi.Core.Security;
using Mochi.Core.Tools;

namespace Mochi.Core.Agent;

public sealed class AgentBuildContext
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
}
