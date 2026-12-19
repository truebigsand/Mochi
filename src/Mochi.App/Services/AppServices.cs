using Mochi.Core.Agent;
using Mochi.Core.Data;
using Mochi.Core.Tools;

namespace Mochi.App.Services;

public sealed class AppServices
{
    public AppServices(string? dataRoot = null)
    {
        DataRoot = dataRoot ?? Environment.GetEnvironmentVariable("MOCHI_DATA_ROOT") ?? MochiPaths.DefaultDataRoot;
        Directory.CreateDirectory(DataRoot);
        Db = new MochiDb(MochiPaths.DatabasePath(DataRoot));
        Db.Initialize();
        Sessions = new SessionStore(Db);
        Approvals = new ApprovalStore(Db);
        Settings = new SettingsService(Db, DataRoot);
        Providers = new ProviderStore(Db);
        Workspaces = new WorkspaceStore(Db);
        PolicyStore = new ToolPolicyStore(Db);
        ToolPolicies = new ToolPolicyService(PolicyStore);
        Events = new SessionEventBus();
        Sessions.RecoverStreamingMessages();
        Runner = new ChatRunner(Sessions, Approvals, Settings, Providers, Workspaces, ToolPolicies, AgentFactory.Create, Events);
    }

    public string DataRoot { get; }
    public MochiDb Db { get; }
    public SessionStore Sessions { get; }
    public ApprovalStore Approvals { get; }
    public SettingsService Settings { get; }
    public ProviderStore Providers { get; }
    public WorkspaceStore Workspaces { get; }
    public ToolPolicyStore PolicyStore { get; }
    public ToolPolicyService ToolPolicies { get; }
    public SessionEventBus Events { get; }
    public ChatRunner Runner { get; }
}
