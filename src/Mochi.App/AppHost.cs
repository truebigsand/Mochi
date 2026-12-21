using Microsoft.Extensions.DependencyInjection;
using Mochi.App.Theme;
using Mochi.Core;
using Mochi.Core.Domain;
using Mochi.Core.Security;
using Mochi.Core.Storage;
using Mochi.Core.Storage.Repositories;
using Mochi.Core.Tools;
using Mochi.App.Platform;
using Mochi.App.Shell;
using Mochi.Core.Diagnostics;
using Mochi.Core.Mcp;
using Mochi.Core.Sessions;

namespace Mochi.App;

public sealed class AppHost : IAsyncDisposable
{
    private readonly ServiceProvider _provider;
    private readonly CancellationTokenSource _backgroundCts = new();

    public AppHost(string dataRoot)
    {
        DataRoot = dataRoot;
        Directory.CreateDirectory(dataRoot);
        Directory.CreateDirectory(AppPaths.SkillsDirectory(dataRoot));

        var services = new ServiceCollection();
        services.AddMochiCore(dataRoot);
        services.AddSingleton<ThemeService>();
        services.AddSingleton<NavigationService>();
        services.AddSingleton<DialogService>();
        _provider = services.BuildServiceProvider();

        Database.Initialize();
        SlashCommands.EnsureBuiltins();
        Templates.EnsureDefaults();
        Conversations.RecoverStreamingMessages();
        Theme.Initialize();
        Telemetry.TryStart();
    }

    public string DataRoot { get; }
    public IServiceProvider Services => _provider;
    public Database Database => _provider.GetRequiredService<Database>();
    public SecretBox Secrets => _provider.GetRequiredService<SecretBox>();
    public AttachmentStore Attachments => _provider.GetRequiredService<AttachmentStore>();
    public AppEventBus Events => _provider.GetRequiredService<AppEventBus>();
    public SettingsRepository Settings => _provider.GetRequiredService<SettingsRepository>();
    public ProviderRepository Providers => _provider.GetRequiredService<ProviderRepository>();
    public WorkspaceRepository Workspaces => _provider.GetRequiredService<WorkspaceRepository>();
    public ConversationRepository Conversations => _provider.GetRequiredService<ConversationRepository>();
    public ApprovalRepository Approvals => _provider.GetRequiredService<ApprovalRepository>();
    public ToolRuleRepository ToolRules => _provider.GetRequiredService<ToolRuleRepository>();
    public CaptureRepository Captures => _provider.GetRequiredService<CaptureRepository>();
    public NoteRepository Notes => _provider.GetRequiredService<NoteRepository>();
    public TodoRepository Todos => _provider.GetRequiredService<TodoRepository>();
    public SlashCommandRepository SlashCommands => _provider.GetRequiredService<SlashCommandRepository>();
    public AgentTemplateRepository Templates => _provider.GetRequiredService<AgentTemplateRepository>();
    public McpRepository McpServers => _provider.GetRequiredService<McpRepository>();
    public ToolPolicyEngine ToolPolicies => _provider.GetRequiredService<ToolPolicyEngine>();
    public ClipboardAdapter Clipboard => _provider.GetRequiredService<ClipboardAdapter>();
    public McpHost Mcp => _provider.GetRequiredService<McpHost>();
    public SessionEngine Sessions => _provider.GetRequiredService<SessionEngine>();
    public TelemetryHost Telemetry => _provider.GetRequiredService<TelemetryHost>();
    public ThemeService Theme => _provider.GetRequiredService<ThemeService>();
    public NavigationService Navigation => _provider.GetRequiredService<NavigationService>();
    public DialogService Dialogs => _provider.GetRequiredService<DialogService>();

    public event Action? McpRefreshed;

    public void StartBackgroundMcpRefresh()
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await Mcp.RefreshAsync(McpServers, _backgroundCts.Token).ConfigureAwait(false);
                McpRefreshed?.Invoke();
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception)
            {
            }
        });
    }

    public async Task RefreshMcpAsync(CancellationToken cancellationToken = default)
    {
        await Mcp.RefreshAsync(McpServers, cancellationToken).ConfigureAwait(false);
        McpRefreshed?.Invoke();
    }

    public string? GetDefaultProviderLabel()
    {
        var profile = Providers.GetDefault() ?? Providers.List().FirstOrDefault();
        return profile is null ? null : $"{profile.Name} · {profile.Model}";
    }

    public async ValueTask DisposeAsync()
    {
        _backgroundCts.Cancel();
        _backgroundCts.Dispose();
        await _provider.DisposeAsync().ConfigureAwait(false);
    }
}
