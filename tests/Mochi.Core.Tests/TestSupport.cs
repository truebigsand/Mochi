using System.Runtime.CompilerServices;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Mochi.Core;
using Mochi.Core.Domain;
using Mochi.Core.Security;
using Mochi.Core.Storage;
using Mochi.Core.Storage.Repositories;
using Mochi.Core.Tools;
using Mochi.Core.Mcp;
using Mochi.Core.Sessions;

namespace Mochi.Core.Tests;

internal sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "MochiTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string Child(params string[] parts)
        => System.IO.Path.Combine([Path, .. parts]);

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

internal sealed class TestHarness : IDisposable
{
    public TempDir Root { get; } = new();
    public string DataRoot => Root.Child("data");
    public string WorkRoot => Root.Child("work");
    public ServiceProvider Services { get; }
    public Database Database => Services.GetRequiredService<Database>();
    public SettingsRepository Settings => Services.GetRequiredService<SettingsRepository>();
    public ProviderRepository Providers => Services.GetRequiredService<ProviderRepository>();
    public WorkspaceRepository Workspaces => Services.GetRequiredService<WorkspaceRepository>();
    public ConversationRepository Conversations => Services.GetRequiredService<ConversationRepository>();
    public ApprovalRepository Approvals => Services.GetRequiredService<ApprovalRepository>();
    public ToolRuleRepository ToolRules => Services.GetRequiredService<ToolRuleRepository>();
    public CaptureRepository Captures => Services.GetRequiredService<CaptureRepository>();
    public NoteRepository Notes => Services.GetRequiredService<NoteRepository>();
    public TodoRepository Todos => Services.GetRequiredService<TodoRepository>();
    public SlashCommandRepository SlashCommands => Services.GetRequiredService<SlashCommandRepository>();
    public AgentTemplateRepository Templates => Services.GetRequiredService<AgentTemplateRepository>();
    public McpRepository McpServers => Services.GetRequiredService<McpRepository>();
    public AttachmentStore Attachments => Services.GetRequiredService<AttachmentStore>();
    public SecretBox Secrets => Services.GetRequiredService<SecretBox>();
    public ToolPolicyEngine Policies => Services.GetRequiredService<ToolPolicyEngine>();
    public AppEventBus Events => Services.GetRequiredService<AppEventBus>();

    public TestHarness()
    {
        Directory.CreateDirectory(DataRoot);
        Directory.CreateDirectory(WorkRoot);
        var collection = new ServiceCollection();
        collection.AddMochiCore(DataRoot);
        Services = collection.BuildServiceProvider();
        Database.Initialize();
        Settings.SetDefaultWorkingDirectory(WorkRoot);
    }

    public SessionEngine CreateEngine(Func<AgentBuildContext, AIAgent> builder)
        => new(new SessionEngineDependencies(
            DataRoot,
            Conversations,
            Approvals,
            Settings,
            Providers,
            Workspaces,
            Captures,
            Notes,
            Todos,
            Attachments,
            Secrets,
            Services.GetRequiredService<IClipboardService>(),
            Policies,
            Events,
            builder,
            Services.GetRequiredService<McpHost>(),
            Templates));

    public AgentBuildContext CreateBuildContext(
        string conversationId,
        AppMode mode = AppMode.Work,
        IReadOnlySet<string>? enabledGroups = null,
        Func<string, string, CancellationToken, Task<string>>? requestCard = null)
    {
        var profile = Providers.GetDefault() ?? Providers.Add("Mock", ProviderKind.OpenAICompatible, "https://example.invalid/v1", "mock-model", "test-key");
        return new AgentBuildContext
        {
            ConversationId = conversationId,
            Mode = mode,
            Profile = profile,
            ApiKey = "test-key",
            PathGuard = new PathGuard(WorkRoot, Settings.GetWhitelistDirectories()),
            ToolPolicies = Policies,
            EnabledToolGroups = enabledGroups ?? ToolGroups.DefaultFor(mode),
            Captures = Captures,
            Notes = Notes,
            Todos = Todos,
            Conversations = Conversations,
            Clipboard = Services.GetRequiredService<IClipboardService>(),
            Secrets = Secrets,
            SearchConfig = Settings.GetSearchConfig(),
            Templates = Templates.List(),
            RequestCardAsync = requestCard,
        };
    }

    public void Dispose()
    {
        Services.DisposeAsync().AsTask().GetAwaiter().GetResult();
        Root.Dispose();
    }
}

internal sealed class ScriptedChatClient(
    Func<IReadOnlyList<ChatMessage>, ChatOptions?, CancellationToken, IAsyncEnumerable<ChatResponseUpdate>> handler) : IChatClient
{
    public List<IReadOnlyList<ChatMessage>> Calls { get; } = [];

    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var list = messages.ToList();
        Calls.Add(list);
        var updates = new List<ChatResponseUpdate>();
        await foreach (var item in handler(list, options, cancellationToken))
        {
            updates.Add(item);
        }

        return updates.ToChatResponse();
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var list = messages.ToList();
        Calls.Add(list);
        await foreach (var item in handler(list, options, cancellationToken))
        {
            yield return item;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;
    public void Dispose() { }
}
