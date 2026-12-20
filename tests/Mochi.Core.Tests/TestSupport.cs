using System.Runtime.CompilerServices;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Mochi.Core.Agent;
using Mochi.Core.Data;
using Mochi.Core.Tools;

namespace Mochi.Core.Tests;

public sealed class TempDb : IDisposable
{
    public TempDb()
    {
        Root = Path.Combine(Path.GetTempPath(), "mochi-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
        Db = new MochiDb(Path.Combine(Root, "mochi.db"));
        Db.Initialize();
    }

    public string Root { get; }
    public MochiDb Db { get; }

    public void Dispose()
    {
        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            foreach (var file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
            {
                try
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                }
            }

            Directory.Delete(Root, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}

public sealed class ScriptedChatClient : IChatClient
{
    private readonly Queue<Func<IReadOnlyList<ChatMessage>, ChatOptions?, IEnumerable<ChatResponseUpdate>>> _turns = new();

    public int Calls { get; private set; }
    public List<IReadOnlyList<ChatMessage>> Seen { get; } = [];

    public ScriptedChatClient Respond(params AIContent[] contents)
    {
        _turns.Enqueue((_, _) => [new ChatResponseUpdate(ChatRole.Assistant, contents)]);
        return this;
    }

    public ScriptedChatClient RespondText(params string[] chunks)
    {
        _turns.Enqueue((_, _) => chunks.Select(chunk => new ChatResponseUpdate(ChatRole.Assistant, chunk)).ToList());
        return this;
    }

    public ScriptedChatClient Fail(Exception exception)
    {
        _turns.Enqueue((_, _) => throw exception);
        return this;
    }

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        Calls++;
        var list = messages.ToList();
        Seen.Add(list);
        if (_turns.Count == 0)
        {
            throw new InvalidOperationException("没有预设的模型响应");
        }

        var turn = _turns.Dequeue();
        foreach (var update in turn(list, options))
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return update;
        }

        await Task.CompletedTask;
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}

public sealed class HangingChatClient : IChatClient
{
    public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        Started.TrySetResult();
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        yield break;
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}

public static class TestTools
{
    public static AIFunction Echo(string name = "echo")
        => AIFunctionFactory.Create((Func<string, string>)(text => name + ":" + text), name, "回显文本");

    public static FunctionCallContent Call(string callId, string name, string text)
        => new(callId, name, new Dictionary<string, object?> { ["text"] = text });

    public static AIFunction ShowCard(AgentBuildContext context)
        => AIFunctionFactory.Create(
            async (string title, string questions, CancellationToken cancellationToken) =>
            {
                if (context.RequestCard is null)
                {
                    return "错误：当前运行环境不支持卡片。";
                }

                return await context.RequestCard(title, questions, cancellationToken);
            },
            "show_card",
            "显示卡片");

    public static AIAgent BuildAgent(AgentBuildContext context, IChatClient chat, IEnumerable<AITool> tools)
    {
        var options = new HarnessAgentOptions
        {
            DisableFileMemory = true,
            DisableWebSearch = true,
            DisableAgentSkillsProvider = true,
            DisableAgentModeProvider = true,
            DisableTodoProvider = true,
            DisableOpenTelemetry = true,
            MaximumIterationsPerRequest = 8,
            ToolApprovalAgentOptions = new ToolApprovalAgentOptions
            {
                AutoApprovalRules =
                [
                    rule => ValueTask.FromResult(context.ToolPolicies.GetEffective(rule.FunctionCallContent.Name) == ToolPolicyKind.Allow),
                ],
            },
            ChatOptions = new ChatOptions { Tools = tools.ToList() },
        };
        return chat.AsHarnessAgent(options);
    }
}

public sealed class AgentTestHost : IDisposable
{
    public AgentTestHost(IEnumerable<AITool>? tools = null)
    {
        Temp = new TempDb();
        Sessions = new SessionStore(Temp.Db);
        Approvals = new ApprovalStore(Temp.Db);
        Settings = new SettingsService(Temp.Db, Temp.Root);
        Providers = new ProviderStore(Temp.Db);
        Workspaces = new WorkspaceStore(Temp.Db);
        Data = new MochiDataStore(Temp.Db);
        Attachments = new AttachmentStore(Temp.Root);
        Clipboard = new ClipboardService();
        PolicyStore = new ToolPolicyStore(Temp.Db);
        Policies = new ToolPolicyService(PolicyStore);
        Profile = Providers.Add("测试模型", ProviderKind.OpenAICompatible, "https://example.invalid/v1", "test-model", "sk-test");
        Settings.SetDefaultModelProfileId(Profile.Id);
        Chat = new ScriptedChatClient();
        Tools = tools?.ToList() ?? [];
        Events.Published += sessionEvent =>
        {
            lock (_seenLock)
            {
                Seen.Add(sessionEvent);
            }
        };
        Runner = NewRunner(Chat, Tools);
    }

    private readonly object _seenLock = new();

    public TempDb Temp { get; }
    public SessionStore Sessions { get; }
    public ApprovalStore Approvals { get; }
    public SettingsService Settings { get; }
    public ProviderStore Providers { get; }
    public WorkspaceStore Workspaces { get; }
    public MochiDataStore Data { get; }
    public AttachmentStore Attachments { get; }
    public ClipboardService Clipboard { get; }
    public ToolPolicyStore PolicyStore { get; }
    public ToolPolicyService Policies { get; }
    public SessionEventBus Events { get; } = new();
    public List<SessionEvent> Seen { get; } = [];
    public ProviderProfile Profile { get; }
    public ScriptedChatClient Chat { get; }
    public IList<AITool> Tools { get; set; }
    public ChatRunner Runner { get; }

    public ChatRunner NewRunner(IChatClient chat, IList<AITool>? tools = null)
        => new(
            Sessions,
            Approvals,
            Settings,
            Providers,
            Workspaces,
            Data,
            Clipboard,
            Policies,
            context => TestTools.BuildAgent(context, chat, tools ?? Tools),
            Events);

    public MessageRecord AssistantMessage(string sessionId)
        => Sessions.GetMessages(sessionId).Last(message => message.Role == MessageRole.Assistant);

    public void Dispose() => Temp.Dispose();
}