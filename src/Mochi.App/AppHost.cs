using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Mochi.App.Abstractions;
using Mochi.App.Platform;
using Mochi.App.Shell;
using Mochi.App.Theme;
using Mochi.Core;
using Mochi.Core.Diagnostics;
using Mochi.Core.Domain;
using Mochi.Core.Mcp;
using Mochi.Core.Security;
using Mochi.Core.Sessions;
using Mochi.Core.Storage;
using Mochi.Core.Storage.Repositories;
using Mochi.Core.Tools;

namespace Mochi.App;

public sealed class AppHost : IAsyncDisposable
{
    private readonly ServiceProvider _provider;
    private readonly CancellationTokenSource _backgroundCts = new();
    private readonly ILogger<AppHost> _logger;

    public AppHost(string dataRoot)
    {
        DataRoot = dataRoot;
        Directory.CreateDirectory(dataRoot);
        Directory.CreateDirectory(AppPaths.SkillsDirectory(dataRoot));

        var services = new ServiceCollection();
        services.AddMochiCore(dataRoot);
        services.AddSingleton<IClipboardService, ClipboardService>();
        services.AddSingleton<IUiDispatcher, WinUiDispatcher>();
        services.AddSingleton<ThemeService>();
        services.AddSingleton<NavigationService>();
        services.AddSingleton<INavigationService>(sp => sp.GetRequiredService<NavigationService>());
        services.AddSingleton<DialogService>();
        services.AddSingleton<IDialogService>(sp => sp.GetRequiredService<DialogService>());
        _provider = services.BuildServiceProvider();
        _logger = _provider.GetRequiredService<ILogger<AppHost>>();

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
    public CaptureRepository Captures => _provider.GetRequiredService<CaptureRepository>();
    public NoteRepository Notes => _provider.GetRequiredService<NoteRepository>();
    public TodoRepository Todos => _provider.GetRequiredService<TodoRepository>();
    public SlashCommandRepository SlashCommands => _provider.GetRequiredService<SlashCommandRepository>();
    public AgentTemplateRepository Templates => _provider.GetRequiredService<AgentTemplateRepository>();
    public McpRepository McpServers => _provider.GetRequiredService<McpRepository>();
    public ToolPolicyEngine ToolPolicies => _provider.GetRequiredService<ToolPolicyEngine>();
    public IClipboardService Clipboard => _provider.GetRequiredService<IClipboardService>();
    public McpHost Mcp => _provider.GetRequiredService<McpHost>();
    public SessionEngine Sessions => _provider.GetRequiredService<SessionEngine>();
    public TelemetryHost Telemetry => _provider.GetRequiredService<TelemetryHost>();
    public ThemeService Theme => _provider.GetRequiredService<ThemeService>();
    public NavigationService Navigation => _provider.GetRequiredService<NavigationService>();
    public DialogService Dialogs => _provider.GetRequiredService<DialogService>();
    public IUiDispatcher Dispatcher => _provider.GetRequiredService<IUiDispatcher>();

    public void StartBackgroundMcpRefresh()
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await Mcp.RefreshAsync(McpServers, _backgroundCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "后台刷新 MCP 服务失败。");
            }
        });
    }

    public Task RefreshMcpAsync(CancellationToken cancellationToken = default)
        => Mcp.RefreshAsync(McpServers, cancellationToken);

    public string? GetDefaultProviderLabel()
    {
        var profile = Providers.GetDefault() ?? Providers.List().FirstOrDefault();
        return profile is null ? null : $"{profile.Name} · {profile.Model}";
    }

    public async ValueTask DisposeAsync()
    {
        _backgroundCts.Cancel();
        _backgroundCts.Dispose();
        Theme.Dispose();
        await _provider.DisposeAsync().ConfigureAwait(false);
    }
}
