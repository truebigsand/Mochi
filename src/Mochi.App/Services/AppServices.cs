using Mochi.Core;
using Mochi.Core.Agent;
using Mochi.Core.Data;
using Mochi.Core.Tools;

namespace Mochi.App.Services;

public sealed class AppServices : IAsyncDisposable
{
    private CancellationTokenSource? _mcpCts;
    private readonly object _mcpLock = new();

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
        if (!Settings.Get(SettingKeys.TemplatesSeeded, false))
        {
            Templates.EnsureDefaults();
            Settings.Set(SettingKeys.TemplatesSeeded, true);
        }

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
        StartBackgroundMcpRefresh();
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
    public string? LastMcpRefreshError { get; private set; }

    public async Task RefreshMcpAsync(CancellationToken cancellationToken = default)
    {
        CancellationTokenSource linked;
        lock (_mcpLock)
        {
            _mcpCts?.Cancel();
            _mcpCts?.Dispose();
            linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _mcpCts = linked;
        }

        try
        {
            await Mcp.RefreshAsync(McpServers, linked.Token).ConfigureAwait(false);
            LastMcpRefreshError = null;
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            // 被新的刷新请求或退出取消
        }
        catch (Exception exception)
        {
            LastMcpRefreshError = exception.Message;
            throw;
        }
    }

    private void StartBackgroundMcpRefresh()
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await RefreshMcpAsync().ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                LastMcpRefreshError = exception.Message;
            }
        });
    }

    public async ValueTask DisposeAsync()
    {
        CancellationTokenSource? cts;
        lock (_mcpLock)
        {
            cts = _mcpCts;
            _mcpCts = null;
        }

        if (cts is not null)
        {
            try
            {
                await cts.CancelAsync().ConfigureAwait(false);
            }
            catch (Exception)
            {
            }

            cts.Dispose();
        }

        try
        {
            await Mcp.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
        }

        try
        {
            Telemetry?.Dispose();
        }
        catch (Exception)
        {
        }
    }
}
