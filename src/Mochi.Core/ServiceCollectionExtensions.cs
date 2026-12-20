using Microsoft.Extensions.DependencyInjection;
using Mochi.Core.AI;
using Mochi.Core.Domain;
using Mochi.Core.Security;
using Mochi.Core.Storage;
using Mochi.Core.Storage.Repositories;
using Mochi.Core.Tools;

namespace Mochi.Core;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddMochiCore(this IServiceCollection services, string dataRoot)
    {
        services.AddSingleton(new Database(AppPaths.DatabasePath(dataRoot)));
        services.AddSingleton<SecretBox>();
        services.AddSingleton(new AttachmentStore(dataRoot));
        services.AddSingleton<AppEventBus>();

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
        services.AddSingleton<ClipboardAdapter>();
        services.AddSingleton<McpHost>();
        services.AddSingleton<TelemetryHost>();
        services.AddSingleton(sp => new SessionEngine(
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
            sp.GetRequiredService<ClipboardAdapter>(),
            sp.GetRequiredService<ToolPolicyEngine>(),
            sp.GetRequiredService<AppEventBus>(),
            AgentBuilder.Create,
            sp.GetRequiredService<McpHost>(),
            sp.GetRequiredService<AgentTemplateRepository>()));

        return services;
    }
}
