using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Mochi.Core.Diagnostics;
using Mochi.Core.Domain;
using Mochi.Core.Security;
using Mochi.Core.Storage;
using Mochi.Core.Storage.Repositories;
using Mochi.Core.Tools;
using Mochi.Core.Mcp;
using Mochi.Core.Sessions;

namespace Mochi.Core;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddMochiCore(this IServiceCollection services, string dataRoot)
    {
        services.AddLogging(builder =>
        {
            builder.ClearProviders();
            builder.SetMinimumLevel(LogLevel.Information);
            builder.AddProvider(new RollingFileLoggerProvider(AppPaths.LogFilePath(dataRoot)));
        });

        services.AddSingleton(new Database(AppPaths.DatabasePath(dataRoot)));
        services.AddSingleton<SecretBox>();
        services.AddSingleton(new AttachmentStore(dataRoot));
        services.AddSingleton(sp => new AppEventBus(sp.GetService<ILogger<AppEventBus>>()));

        services.AddSingleton(sp => new SettingsRepository(sp.GetRequiredService<Database>(), dataRoot));
        services.AddSingleton<ProviderRepository>();
        services.AddSingleton<WorkspaceRepository>();
        services.AddSingleton<ConversationRepository>();
        services.AddSingleton<ApprovalRepository>();
        services.AddSingleton<ToolRuleRepository>();
        services.AddSingleton<CaptureRepository>();
        services.AddSingleton<NoteRepository>();
        services.AddSingleton<TodoRepository>();
        services.AddSingleton<SlashCommandRepository>();
        services.AddSingleton<AgentTemplateRepository>();
        services.AddSingleton<McpRepository>();

        services.AddSingleton<ToolPolicyEngine>();
        services.AddSingleton<IClipboardService, ClipboardAdapter>();
        services.AddSingleton(sp => new McpHost(sp.GetService<ILogger<McpHost>>()));
        services.AddSingleton(sp => new TelemetryHost(sp.GetRequiredService<SettingsRepository>(), sp.GetService<ILogger<TelemetryHost>>()));
        services.AddSingleton(sp => new SessionEngine(new SessionEngineDependencies(
            dataRoot,
            sp.GetRequiredService<ConversationRepository>(),
            sp.GetRequiredService<ApprovalRepository>(),
            sp.GetRequiredService<SettingsRepository>(),
            sp.GetRequiredService<ProviderRepository>(),
            sp.GetRequiredService<WorkspaceRepository>(),
            sp.GetRequiredService<CaptureRepository>(),
            sp.GetRequiredService<NoteRepository>(),
            sp.GetRequiredService<TodoRepository>(),
            sp.GetRequiredService<AttachmentStore>(),
            sp.GetRequiredService<SecretBox>(),
            sp.GetRequiredService<IClipboardService>(),
            sp.GetRequiredService<ToolPolicyEngine>(),
            sp.GetRequiredService<AppEventBus>(),
            AgentBuilder.Create,
            sp.GetRequiredService<McpHost>(),
            sp.GetRequiredService<AgentTemplateRepository>(),
            sp.GetService<ILogger<SessionEngine>>())));

        return services;
    }
}
