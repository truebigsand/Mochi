using Mochi.Core;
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
        Data = new MochiDataStore(Db);
        SlashCommands = new SlashCommandStore(Db);
        SlashCommands.EnsureBuiltins();
        Templates = new AgentTemplateStore(Db);
        Templates.EnsureDefaults();
        McpServers = new McpServerStore(Db);
        Mcp = new McpManager();
        Directory.CreateDirectory(MochiPaths.SkillsDirectory(DataRoot));
        Attachments = new AttachmentStore(DataRoot);
        Clipboard = new ClipboardService();
        PolicyStore = new ToolPolicyStore(Db);
        ToolPolicies = new ToolPolicyService(PolicyStore);
        Events = new SessionEventBus();
        Sessions.RecoverStreamingMessages();
        Telemetry = TelemetryService.TryStart(Settings);
        Runner = new ChatRunner(Sessions, Approvals, Settings, Providers, Workspaces, Data, Clipboard, ToolPolicies, AgentFactory.Create, Events, Mcp, Templates);
        _ = RefreshMcpAsync();
    }

    public string DataRoot { get; }
    public MochiDb Db { get; }
    public SessionStore Sessions { get; }
    public ApprovalStore Approvals { get; }
    public SettingsService Settings { get; }
    public ProviderStore Providers { get; }
    public WorkspaceStore Workspaces { get; }
    public MochiDataStore Data { get; }
    public SlashCommandStore SlashCommands { get; }
    public AgentTemplateStore Templates { get; }
    public McpServerStore McpServers { get; }
    public McpManager Mcp { get; }
    public OpenTelemetry.Trace.TracerProvider? Telemetry { get; }
    public AttachmentStore Attachments { get; }
    public ClipboardService Clipboard { get; }
    public ToolPolicyStore PolicyStore { get; }
    public ToolPolicyService ToolPolicies { get; }
    public SessionEventBus Events { get; }
    public ChatRunner Runner { get; }

    public Task RefreshMcpAsync() => Mcp.RefreshAsync(McpServers);
}