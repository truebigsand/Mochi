using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Mochi.Core.Domain;
using Mochi.Core.Storage;
using Mochi.Core.Tools;

namespace Mochi.Core.Sessions;

internal sealed class SessionTurnRunner(
    SessionRuntimeContext ctx,
    Func<string, string, string, CancellationToken, Task<string>> requestCardAsync,
    Action<MessageEntry> expirePendingCards)
{
    private const int MaxToolResultChars = 32_000;

    public async Task RunTurnCoreAsync(
        Conversation conv,
        string text,
        ProviderProfile profile,
        string apiKey,
        IReadOnlyList<MessageReference> references,
        IReadOnlyList<AttachmentInput> attachments,
        CancellationToken cancellationToken)
    {
        var pathGuard = ctx.CreatePathGuard(conv, references);
        var userChatMessage = ctx.Composer.BuildUserChatMessage(text, references, attachments, pathGuard);

        var userBlocks = PromptComposer.BuildUserBlocks(text, references, attachments);
        var userMessage = ctx.Conversations.AppendMessage(conv.Id, MessageRole.User, MessageStatus.Complete, userBlocks, profile.Id);
        ctx.PublishMessage(userMessage);

        var assistant = ctx.Conversations.AppendMessage(conv.Id, MessageRole.Assistant, MessageStatus.Streaming, [], profile.Id);
        ctx.PublishMessage(assistant);

        var latestConv = ctx.Conversations.Get(conv.Id) ?? conv;
        var newTitle = latestConv.Title == PromptComposer.DefaultTitle && !string.IsNullOrWhiteSpace(text)
            ? PromptComposer.MakeTitle(text)
            : latestConv.Title;
        var now = SqliteUtil.NowMs();
        ctx.Conversations.UpdateTitleAndProvider(latestConv.Id, newTitle, profile.Id, now);
        var updatedConv = latestConv with
        {
            Title = newTitle,
            ProviderId = profile.Id,
            UpdatedAt = now,
        };
        ctx.Publish(new ConversationChangedEvent(updatedConv));

        await ExecuteTurnAsync(updatedConv, assistant, userMessage.Seq, profile, apiKey, userChatMessage, cancellationToken);
    }

    public async Task<BuiltAgent> BuildAgentAsync(
        Conversation conv,
        ProviderProfile profile,
        string apiKey,
        List<IDisposable> disposables,
        CancellationToken cancellationToken)
    {
        var pathGuard = ctx.CreatePathGuard(conv);
        var workspace = conv.WorkspaceId is null ? null : ctx.Workspaces.Get(conv.WorkspaceId);
        var enabledGroups = conv.EnabledToolGroups is { Count: > 0 }
            ? new HashSet<string>(conv.EnabledToolGroups, StringComparer.OrdinalIgnoreCase)
            : ToolGroups.DefaultFor(conv.Mode);
        var templateList = conv.Mode == AppMode.Work ? (ctx.Templates?.List() ?? []) : [];
        var providerOverrides = LoadProviderOverrides(templateList, profile.Id);
        var skillDirectories = conv.Mode == AppMode.Work ? CollectSkillDirectories(workspace?.RootPath) : [];
        var sessionAllowSnapshot = ctx.GetSessionAllowSnapshot(conv.Id);
        var todoProvider = new TodoProvider();
        var modeProvider = new AgentModeProvider(new AgentModeProviderOptions());

        var context = new AgentBuildContext
        {
            ConversationId = conv.Id,
            Mode = conv.Mode,
            Profile = profile,
            ApiKey = apiKey,
            PathGuard = pathGuard,
            ToolPolicies = ctx.ToolPolicies,
            EnabledToolGroups = enabledGroups,
            Captures = ctx.Captures,
            Notes = ctx.Notes,
            Todos = ctx.Todos,
            Conversations = ctx.Conversations,
            Clipboard = ctx.Clipboard,
            Secrets = ctx.Secrets,
            SearchConfig = ctx.Settings.GetSearchConfig(),
            Mcp = conv.Mode == AppMode.Work ? ctx.Mcp : null,
            Templates = templateList,
            ProviderOverrides = providerOverrides,
            SkillDirectories = skillDirectories,
            SessionAllowTools = sessionAllowSnapshot,
            TodoProvider = todoProvider,
            ModeProvider = modeProvider,
            RequestCardAsync = (title, json, ct) => requestCardAsync(conv.Id, title, json, ct),
            NotifyDataChanged = kind => ctx.Publish(new DataChangedEvent(kind)),
            RegisterDisposable = d => disposables.Add(d),
            Logger = ctx.Logger,
        };

        var agent = ctx.AgentBuilder(context);
        var snapshot = conv.SnapshotJson;
        AgentSession agentSession;
        var snapshotReset = false;
        if (string.IsNullOrEmpty(snapshot))
        {
            agentSession = await agent.CreateSessionAsync(cancellationToken);
        }
        else
        {
            try
            {
                using var document = JsonDocument.Parse(snapshot);
                agentSession = await agent.DeserializeSessionAsync(document.RootElement.Clone(), cancellationToken: cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is JsonException or InvalidOperationException or NotSupportedException or ArgumentException)
            {
                ctx.Logger?.LogWarning(ex, "对话 {ConversationId} 快照反序列化失败，已重置会话上下文。", conv.Id);
                agentSession = await agent.CreateSessionAsync(cancellationToken);
                snapshotReset = true;
            }
        }

        return new BuiltAgent(agent, agentSession, todoProvider, modeProvider, snapshotReset);
    }

    public async Task RunBuiltTurnAsync(
        Conversation conv,
        MessageEntry assistant,
        BuiltAgent built,
        int userSeq,
        ChatMessage input,
        CancellationToken cancellationToken)
    {
        var state = new TurnState(conv, assistant, built.Agent, built.AgentSession, built.TodoProvider, built.ModeProvider, userSeq);
        if (built.SnapshotReset)
        {
            AddNotice(state, "提示：历史会话快照与当前模型不兼容，已重置上下文。");
        }

        if (conv.Mode == AppMode.Work)
        {
            await PublishHarnessStateAsync(state, cancellationToken);
        }

        try
        {
            await DriveAsync(state, input, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            RollBackTurn(state, null, canceled: true);
        }
        catch (Exception ex)
        {
            RollBackTurn(state, ex, canceled: false);
        }
        finally
        {
            ctx.MessageLocks.TryRemove(state.Assistant.Id, out _);
        }
    }

    public void FailOrInterruptMessage(MessageEntry assistant, Exception? error, bool canceled)
    {
        expirePendingCards(assistant);
        lock (ctx.GetMessageLock(assistant.Id))
        {
            ExpirePendingApprovalBlocks(assistant);
            foreach (var block in assistant.Blocks.Where(b => b.Kind == BlockKind.ToolCall && b.Status == "running"))
            {
                block.Status = "interrupted";
            }

            if (error is not null)
            {
                assistant.Blocks.Add(new MessageBlock { Kind = BlockKind.Error, ErrorMessage = error.Message });
            }

            assistant = assistant with { Status = canceled ? MessageStatus.Interrupted : MessageStatus.Failed };
            ctx.Conversations.UpdateMessage(assistant);
            ctx.PublishMessage(assistant);
        }
    }

    private async Task ExecuteTurnAsync(
        Conversation conv,
        MessageEntry assistant,
        int userSeq,
        ProviderProfile profile,
        string apiKey,
        ChatMessage userChatMessage,
        CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        ctx.RegisterActive(conv.Id, linked);
        var disposables = new List<IDisposable>();
        try
        {
            BuiltAgent built;
            try
            {
                built = await BuildAgentAsync(conv, profile, apiKey, disposables, linked.Token);
            }
            catch (OperationCanceledException)
            {
                FailOrInterruptMessage(assistant, null, canceled: true);
                return;
            }
            catch (Exception ex)
            {
                FailOrInterruptMessage(assistant, ex, canceled: false);
                return;
            }

            await RunBuiltTurnAsync(conv, assistant, built, userSeq, userChatMessage, linked.Token);
        }
        finally
        {
            ctx.UnregisterActive(conv.Id, linked);
            ctx.DisposeAll(disposables);
            ctx.MessageLocks.TryRemove(assistant.Id, out _);
        }
    }

    private async Task DriveAsync(TurnState state, ChatMessage input, CancellationToken cancellationToken)
    {
        ctx.CurrentAssistants[state.Conversation.Id] = state.Assistant;
        try
        {
            state.PendingApprovals.Clear();
            await foreach (var update in state.Agent.RunStreamingAsync(input, state.AgentSession, null, cancellationToken).WithCancellation(cancellationToken))
            {
                ProcessUpdate(state, update);
            }

            if (state.PendingApprovals.Count > 0)
            {
                await PersistApprovalPauseAsync(state, cancellationToken);
            }
            else
            {
                await CompleteTurnAsync(state, cancellationToken);
            }
        }
        finally
        {
            ctx.CurrentAssistants.TryRemove(state.Conversation.Id, out _);
        }
    }

    private void ProcessUpdate(TurnState state, AgentResponseUpdate update)
    {
        var forceEmit = false;
        var auditDirty = false;
        lock (ctx.GetMessageLock(state.Assistant.Id))
        {
            foreach (var content in update.Contents)
            {
                switch (content)
                {
                    case TextContent text when !string.IsNullOrEmpty(text.Text):
                        AppendText(state, text.Text);
                        break;

                    case FunctionCallContent call:
                        AddToolCall(state, call);
                        forceEmit = true;
                        auditDirty = true;
                        break;

                    case FunctionResultContent result:
                        AddToolResult(state, result);
                        forceEmit = true;
                        auditDirty = true;
                        break;

                    case ToolApprovalRequestContent request:
                        AddApprovalRequest(state, request);
                        forceEmit = true;
                        break;

                    case ErrorContent error:
                        state.Assistant.Blocks.Add(new MessageBlock { Kind = BlockKind.Error, ErrorMessage = error.Message });
                        forceEmit = true;
                        break;
                }
            }
        }

        if (forceEmit)
        {
            Emit(state, force: true);
        }
        else if (state.TextDirty && (DateTime.UtcNow - state.LastEmitUtc).TotalMilliseconds >= 50)
        {
            Emit(state, force: false);
        }

        if (auditDirty)
        {
            ctx.Publish(new AuditChangedEvent(state.Conversation.Id));
        }
    }

    private async Task PersistApprovalPauseAsync(TurnState state, CancellationToken cancellationToken)
    {
        var snapshot = await state.Agent.SerializeSessionAsync(state.AgentSession, cancellationToken: cancellationToken);
        var snapshotJson = snapshot.GetRawText();
        var pendingEntries = new List<ApprovalEntry>();
        var now = SqliteUtil.NowMs();

        foreach (var request in state.PendingApprovals)
        {
            var call = request.ToolCall as FunctionCallContent;
            var toolName = call?.Name ?? "unknown";
            var argsJson = SessionRuntimeContext.SerializeArgs(call?.Arguments);
            var reqJson = JsonSerializer.Serialize(request, AIJsonUtilities.DefaultOptions);
            pendingEntries.Add(new ApprovalEntry(
                SessionRuntimeContext.NewId(),
                state.Conversation.Id,
                state.Assistant.Id,
                request.RequestId,
                toolName,
                ToolPolicyEngine.GetRisk(toolName),
                argsJson,
                reqJson,
                state.Conversation.Mode,
                Decision: null,
                Scope: null,
                Reason: null,
                CreatedAt: now,
                DecidedAt: null));
        }

        lock (ctx.GetMessageLock(state.Assistant.Id))
        {
            state.Assistant = state.Assistant with { Status = MessageStatus.WaitingApproval };
            ctx.Conversations.PauseTurnForApproval(state.Assistant, snapshotJson, pendingEntries, ctx.Approvals);
            ctx.PublishMessage(state.Assistant);
        }

        if (state.Conversation.Mode == AppMode.Work)
        {
            await PublishHarnessStateAsync(state, cancellationToken);
        }

        ctx.Publish(new AuditChangedEvent(state.Conversation.Id));
    }

    private async Task CompleteTurnAsync(TurnState state, CancellationToken cancellationToken)
    {
        var snapshot = await state.Agent.SerializeSessionAsync(state.AgentSession, cancellationToken: cancellationToken);
        var snapshotJson = snapshot.GetRawText();
        lock (ctx.GetMessageLock(state.Assistant.Id))
        {
            state.Assistant = state.Assistant with { Status = MessageStatus.Complete };
            ctx.Conversations.CompleteTurn(state.Assistant, state.UserMessageSeq, snapshotJson);
            ctx.PublishMessage(state.Assistant);
        }

        if (state.Conversation.Mode == AppMode.Work)
        {
            await PublishHarnessStateAsync(state, cancellationToken);
        }
    }

    private void RollBackTurn(TurnState state, Exception? error, bool canceled)
    {
        expirePendingCards(state.Assistant);
        lock (ctx.GetMessageLock(state.Assistant.Id))
        {
            ExpirePendingApprovalBlocks(state.Assistant);
            foreach (var block in state.Assistant.Blocks.Where(b => b.Kind == BlockKind.ToolCall && b.Status == "running"))
            {
                block.Status = "interrupted";
            }

            if (error is not null)
            {
                state.Assistant.Blocks.Add(new MessageBlock { Kind = BlockKind.Error, ErrorMessage = error.Message });
            }

            state.Assistant = state.Assistant with { Status = canceled ? MessageStatus.Interrupted : MessageStatus.Failed };
            ctx.Conversations.UpdateMessage(state.Assistant);
            ctx.PublishMessage(state.Assistant);
        }

        ctx.Publish(new AuditChangedEvent(state.Conversation.Id));
    }

    private static async Task<HarnessState> ReadHarnessStateAsync(
        AgentSession agentSession,
        TodoProvider todoProvider,
        AgentModeProvider modeProvider,
        CancellationToken cancellationToken)
    {
        var mode = await modeProvider.GetModeAsync(agentSession, cancellationToken);
        var todos = await todoProvider.GetAllTodosAsync(agentSession, cancellationToken) ?? [];
        return new HarnessState(string.IsNullOrWhiteSpace(mode) ? "plan" : mode, todos);
    }

    private async Task PublishHarnessStateAsync(TurnState state, CancellationToken cancellationToken)
    {
        if (state.Conversation.Mode != AppMode.Work)
        {
            return;
        }

        try
        {
            var harness = await ReadHarnessStateAsync(state.AgentSession, state.TodoProvider, state.ModeProvider, cancellationToken);
            ctx.Publish(new HarnessStateEvent(state.Conversation.Id, harness.Mode, harness.Todos));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            ctx.Logger?.LogDebug(ex, "读取对话 {ConversationId} 的 Harness 状态失败。", state.Conversation.Id);
        }
    }

    private static void AppendText(TurnState state, string chunk)
    {
        if (state.Assistant.Blocks.Count > 0 && state.Assistant.Blocks[^1].Kind == BlockKind.Text)
        {
            state.Assistant.Blocks[^1].Text = (state.Assistant.Blocks[^1].Text ?? "") + chunk;
        }
        else
        {
            state.Assistant.Blocks.Add(new MessageBlock { Kind = BlockKind.Text, Text = chunk });
        }

        state.TextDirty = true;
    }

    private static void AddToolCall(TurnState state, FunctionCallContent call)
    {
        state.Assistant.Blocks.Add(new MessageBlock
        {
            Kind = BlockKind.ToolCall,
            CallId = call.CallId,
            ToolName = call.Name,
            ToolRisk = ToolPolicyEngine.GetRisk(call.Name).ToString().ToLowerInvariant(),
            ArgsJson = SessionRuntimeContext.SerializeArgs(call.Arguments),
            Status = "running",
        });
    }

    private static void AddToolResult(TurnState state, FunctionResultContent result)
    {
        var raw = result.Result?.ToString() ?? "";
        var isError = raw.StartsWith("错误：", StringComparison.Ordinal) || result.Exception is not null;
        if (result.Exception is not null && string.IsNullOrEmpty(raw))
        {
            raw = result.Exception.Message;
        }

        var truncated = ToolText.Truncate(raw, MaxToolResultChars);
        var matching = state.Assistant.Blocks.LastOrDefault(b => b.Kind == BlockKind.ToolCall && b.CallId == result.CallId);
        if (matching is not null)
        {
            matching.Status = isError ? "error" : "done";
            matching.IsError = isError;
        }

        state.Assistant.Blocks.Add(new MessageBlock
        {
            Kind = BlockKind.ToolResult,
            CallId = result.CallId,
            ToolName = matching?.ToolName,
            Result = truncated,
            IsError = isError,
            Status = isError ? "error" : "done",
        });
    }

    private static void AddApprovalRequest(TurnState state, ToolApprovalRequestContent request)
    {
        var call = request.ToolCall as FunctionCallContent;
        var toolName = call?.Name ?? "unknown";
        state.PendingApprovals.Add(request);
        state.Assistant.Blocks.Add(new MessageBlock
        {
            Kind = BlockKind.ApprovalRequest,
            RequestId = request.RequestId,
            CallId = call?.CallId,
            ToolName = toolName,
            ToolRisk = ToolPolicyEngine.GetRisk(toolName).ToString().ToLowerInvariant(),
            ArgsJson = SessionRuntimeContext.SerializeArgs(call?.Arguments),
            Decision = "pending",
            Status = "pending",
        });
    }

    private static void ExpirePendingApprovalBlocks(MessageEntry assistant)
    {
        foreach (var block in assistant.Blocks.Where(b => b.Kind == BlockKind.ApprovalRequest && b.Decision == "pending"))
        {
            block.Decision = "expired";
            block.Status = "done";
        }
    }

    private void AddNotice(TurnState state, string text)
    {
        lock (ctx.GetMessageLock(state.Assistant.Id))
        {
            state.Assistant.Blocks.Add(new MessageBlock { Kind = BlockKind.Text, Text = text + "\n\n" });
        }
    }

    private void Emit(TurnState state, bool force)
    {
        lock (ctx.GetMessageLock(state.Assistant.Id))
        {
            if (force)
            {
                ctx.Conversations.UpdateMessage(state.Assistant);
            }

            state.TextDirty = false;
            state.LastEmitUtc = DateTime.UtcNow;
            ctx.PublishMessage(state.Assistant);
        }
    }

    private Dictionary<string, (ProviderProfile Profile, string ApiKey)> LoadProviderOverrides(
        IReadOnlyList<AgentTemplate> templateList,
        string mainProviderId)
    {
        var map = new Dictionary<string, (ProviderProfile Profile, string ApiKey)>(StringComparer.Ordinal);
        foreach (var id in templateList
                     .Select(t => t.ProviderId)
                     .Where(id => !string.IsNullOrWhiteSpace(id) && !string.Equals(id, mainProviderId, StringComparison.Ordinal))
                     .Distinct(StringComparer.Ordinal))
        {
            var profile = ctx.Providers.Get(id!);
            if (profile is null)
            {
                continue;
            }

            if (ctx.Providers.TryGetApiKey(profile.Id, out var key, out var keyErr))
            {
                map[profile.Id] = (profile, key);
            }
            else if (!string.IsNullOrWhiteSpace(keyErr))
            {
                ctx.Logger?.LogWarning("加载子代理提供方 {ProviderName} 的密钥失败：{Error}", profile.Name, keyErr);
            }
        }

        return map;
    }

    private List<string> CollectSkillDirectories(string? workspaceRoot)
    {
        var dirs = new List<string>();
        var appSkills = AppPaths.SkillsDirectory(ctx.DataRoot);
        if (Directory.Exists(appSkills))
        {
            dirs.Add(appSkills);
        }

        foreach (var extra in ctx.Settings.Get(SettingKeys.ExtraSkillDirectories, new List<string>()))
        {
            if (!string.IsNullOrWhiteSpace(extra) && Directory.Exists(extra))
            {
                dirs.Add(extra);
            }
        }

        if (!string.IsNullOrWhiteSpace(workspaceRoot))
        {
            foreach (var rel in new[] { ".agents/skills", "skills" })
            {
                var candidate = Path.Combine(workspaceRoot, rel);
                if (Directory.Exists(candidate))
                {
                    dirs.Add(candidate);
                }
            }
        }

        return dirs;
    }

    internal sealed record BuiltAgent(
        AIAgent Agent,
        AgentSession AgentSession,
        TodoProvider TodoProvider,
        AgentModeProvider ModeProvider,
        bool SnapshotReset);

    private sealed class TurnState(
        Conversation conversation,
        MessageEntry assistant,
        AIAgent agent,
        AgentSession agentSession,
        TodoProvider todoProvider,
        AgentModeProvider modeProvider,
        int userMessageSeq)
    {
        public Conversation Conversation { get; } = conversation;
        public MessageEntry Assistant { get; set; } = assistant;
        public AIAgent Agent { get; } = agent;
        public AgentSession AgentSession { get; } = agentSession;
        public TodoProvider TodoProvider { get; } = todoProvider;
        public AgentModeProvider ModeProvider { get; } = modeProvider;
        public int UserMessageSeq { get; } = userMessageSeq;
        public List<ToolApprovalRequestContent> PendingApprovals { get; } = [];
        public DateTime LastEmitUtc { get; set; } = DateTime.MinValue;
        public bool TextDirty { get; set; }
    }
}
