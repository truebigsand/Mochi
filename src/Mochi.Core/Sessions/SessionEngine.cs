using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Mochi.Core.Domain;
using Mochi.Core.Security;
using Mochi.Core.Storage;
using Mochi.Core.Storage.Repositories;
using Mochi.Core.Tools;
using Mochi.Core.Mcp;

namespace Mochi.Core.Sessions;

public sealed partial class SessionEngine(
    string dataRoot,
    ConversationRepository conversations,
    ApprovalRepository approvals,
    SettingsRepository settings,
    ProviderRepository providers,
    WorkspaceRepository workspaces,
    CaptureRepository captures,
    NoteRepository notes,
    TodoRepository todos,
    AttachmentStore attachmentStore,
    SecretBox secrets,
    IClipboardService clipboard,
    ToolPolicyEngine toolPolicies,
    AppEventBus events,
    Func<AgentBuildContext, AIAgent> agentBuilder,
    McpHost? mcp = null,
    AgentTemplateRepository? templates = null,
    ILogger<SessionEngine>? logger = null)
{
    private const int MaxToolResultChars = 32_000;
    private readonly PromptComposer _composer = new(dataRoot, captures, notes, todos, conversations);
    private readonly Dictionary<string, GateEntry> _locks = new(StringComparer.Ordinal);
    private readonly object _locksGuard = new();
    private readonly ConcurrentDictionary<string, object> _messageLocks = new();
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _active = new();
    private readonly ConcurrentDictionary<string, MessageEntry> _currentAssistants = new();
    private readonly ConcurrentDictionary<string, PendingCard> _pendingCards = new();
    private readonly ConcurrentDictionary<string, HashSet<string>> _sessionAllow = new();
    private readonly object _activeLock = new();

    public void ForgetConversation(string conversationId)
    {
        lock (_activeLock)
        {
            _active.TryRemove(conversationId, out _);
        }

        _currentAssistants.TryRemove(conversationId, out _);
        _sessionAllow.TryRemove(conversationId, out _);
    }

    public Conversation UpdateToolGroups(string conversationId, IReadOnlyCollection<string> groups)
    {
        var current = conversations.Get(conversationId) ?? throw new InvalidOperationException("对话不存在。");
        var normalized = groups
            .Where(g => !string.IsNullOrWhiteSpace(g))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g, StringComparer.Ordinal)
            .ToList();
        var updated = current with { EnabledToolGroups = normalized, UpdatedAt = SqliteUtil.NowMs() };
        conversations.Update(updated);
        Publish(new ConversationChangedEvent(updated));
        return updated;
    }

    public IReadOnlyList<AuditEntry> ListAuditEntries(string conversationId)
    {
        var entries = new List<AuditEntry>();
        var approvalList = approvals.ListByConversation(conversationId);
        foreach (var approval in approvalList)
        {
            var summary = ToolText.Truncate(approval.ArgsJson, 200, "…");
            entries.Add(new AuditEntry(
                "approval",
                approval.ToolName,
                approval.Risk,
                summary,
                approval.Decision ?? "pending",
                approval.Scope,
                IsError: string.Equals(approval.Decision, "denied", StringComparison.OrdinalIgnoreCase),
                Timestamp: approval.DecidedAt ?? approval.CreatedAt));
        }

        var messages = conversations.GetMessages(conversationId);
        foreach (var msg in messages)
        {
            var resultsByCall = msg.Blocks
                .Where(b => b.Kind == BlockKind.ToolResult && !string.IsNullOrEmpty(b.CallId))
                .GroupBy(b => b.CallId!)
                .ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);

            foreach (var call in msg.Blocks.Where(b => b.Kind == BlockKind.ToolCall))
            {
                var result = call.CallId is not null && resultsByCall.TryGetValue(call.CallId, out var r) ? r : null;
                var toolName = call.ToolName ?? "unknown";
                var risk = ToolPolicyEngine.GetRisk(toolName);
                var summary = result is not null
                    ? ToolText.Truncate(result.Result ?? call.ArgsJson, 180, "…")
                    : ToolText.Truncate(call.ArgsJson, 180, "…");
                entries.Add(new AuditEntry(
                    "tool",
                    toolName,
                    risk,
                    summary,
                    Decision: call.Status,
                    Scope: null,
                    IsError: result?.IsError == true || call.Status == "error",
                    Timestamp: msg.CreatedAt));
            }
        }

        return entries.OrderByDescending(e => e.Timestamp).ToList();
    }

    public async Task RunTurnAsync(
        string conversationId,
        string text,
        string? providerId = null,
        IReadOnlyList<MessageReference>? references = null,
        IReadOnlyList<AttachmentInput>? attachments = null,
        CancellationToken cancellationToken = default)
    {
        using var lease = await AcquireEditGateAsync(conversationId, cancellationToken);
        var conv = conversations.Get(conversationId) ?? throw new InvalidOperationException("对话不存在。");
        var resolved = ResolveProvider(conv, providerId);
        await RunTurnCoreAsync(conv, text, resolved.Profile, resolved.ApiKey, references ?? [], attachments ?? [], cancellationToken);
    }

    public async Task ResolveApprovalAsync(
        string conversationId,
        string requestId,
        ApprovalDecision decision,
        ApprovalScope scope,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var lease = await AcquireRunGateAsync(conversationId, cancellationToken);
        RegisterActive(conversationId, linked);
        try
        {
            var approval = approvals.GetByRequestId(conversationId, requestId);
            if (approval is null || approval.Decision is not null)
            {
                throw new InvalidOperationException("审批请求不存在或已处理。");
            }

            if (approval.ConversationId != conversationId)
            {
                throw new InvalidOperationException("审批请求不属于当前对话。");
            }

            var conv = conversations.Get(conversationId) ?? throw new InvalidOperationException("对话不存在。");
            var messages = conversations.GetMessages(conversationId);
            var assistant = messages.FirstOrDefault(m => m.Id == approval.MessageId)
                            ?? throw new InvalidOperationException("待审批的消息不存在。");
            var resolved = ResolveProvider(conv, null);
            var effectiveScope = decision == ApprovalDecision.Denied && scope == ApprovalScope.Session
                ? ApprovalScope.Once
                : scope;

            var request = JsonSerializer.Deserialize<ToolApprovalRequestContent>(approval.RequestJson, AIJsonUtilities.DefaultOptions)
                          ?? throw new InvalidOperationException("审批请求数据损坏。");

            AIContent responseContent = (decision, effectiveScope) switch
            {
                (ApprovalDecision.Approved, ApprovalScope.Session or ApprovalScope.Always) => request.CreateAlwaysApproveToolResponse(reason),
                _ => request.CreateResponse(decision == ApprovalDecision.Approved, reason),
            };

            var disposables = new List<IDisposable>();
            BuiltAgent built;
            try
            {
                built = await BuildAgentAsync(conv, resolved.Profile, resolved.ApiKey, disposables, linked.Token);
            }
            catch (OperationCanceledException)
            {
                DisposeAll(disposables);
                FailOrInterruptMessage(assistant, null, canceled: true);
                return;
            }
            catch (Exception ex)
            {
                DisposeAll(disposables);
                FailOrInterruptMessage(assistant, ex, canceled: false);
                return;
            }

            try
            {
                // 先确认 Agent 构建成功，再持久化 Always/Session 授权规则。
                if (decision == ApprovalDecision.Approved)
                {
                    if (effectiveScope == ApprovalScope.Always)
                    {
                        toolPolicies.SetOverride(approval.ToolName, ToolPolicy.Allow);
                        TryWhitelistReadApproval(conv, approval);
                    }
                    else if (effectiveScope == ApprovalScope.Session)
                    {
                        var allowSet = _sessionAllow.GetOrAdd(conversationId, _ => new HashSet<string>(StringComparer.Ordinal));
                        lock (allowSet)
                        {
                            allowSet.Add(approval.ToolName);
                        }
                    }
                }
                else if (effectiveScope == ApprovalScope.Always)
                {
                    toolPolicies.SetOverride(approval.ToolName, ToolPolicy.Deny);
                }

                approvals.RecordDecision(approval.Id, decision, effectiveScope, reason);
                Publish(new AuditChangedEvent(conversationId));

                lock (GetMessageLock(assistant.Id))
                {
                    foreach (var block in assistant.Blocks.Where(b => b.Kind == BlockKind.ApprovalRequest && b.RequestId == requestId))
                    {
                        block.Decision = decision.ToString().ToLowerInvariant();
                        block.Scope = effectiveScope.ToString().ToLowerInvariant();
                        block.Reason = reason;
                    }

                    assistant = assistant with { Status = MessageStatus.Streaming };
                    conversations.UpdateMessage(assistant);
                    PublishMessage(assistant);
                }

                await RunBuiltTurnAsync(conv, assistant, built, assistant.Seq - 1, new ChatMessage(ChatRole.User, [responseContent]), linked.Token);
            }
            finally
            {
                DisposeAll(disposables);
            }
        }
        finally
        {
            UnregisterActive(conversationId, linked);
        }
    }

    public async Task CancelTurnAsync(string conversationId)
    {
        CancellationTokenSource? active;
        lock (_activeLock)
        {
            _active.TryGetValue(conversationId, out active);
            if (active is not null)
            {
                foreach (var pending in _pendingCards.Values.Where(card => card.ConversationId == conversationId))
                {
                    pending.Completion.TrySetCanceled();
                }

                try
                {
                    active.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }

                return;
            }
        }

        using var lease = await TryAcquireGateAsync(conversationId);
        if (lease is null)
        {
            return;
        }

        var pendingApprovals = approvals.ListPending(conversationId);
        if (pendingApprovals.Count == 0)
        {
            return;
        }

        approvals.RecordDecisions(pendingApprovals.Select(p => p.Id), ApprovalDecision.Denied, ApprovalScope.Once, "用户取消");

        var messageIds = pendingApprovals.Select(p => p.MessageId).Distinct(StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
        var messages = conversations.GetMessages(conversationId);
        foreach (var msg in messages.Where(m => messageIds.Contains(m.Id)))
        {
            lock (GetMessageLock(msg.Id))
            {
                foreach (var block in msg.Blocks.Where(b => b.Kind == BlockKind.ApprovalRequest && b.Decision == "pending"))
                {
                    block.Decision = "expired";
                }

                var updatedMsg = msg with { Status = MessageStatus.Interrupted };
                conversations.UpdateMessage(updatedMsg);
                PublishMessage(updatedMsg);
            }
        }

        var conv = conversations.Get(conversationId);
        if (conv is not null)
        {
            var latest = conversations.GetLatestSnapshotBefore(conversationId, int.MaxValue);
            conversations.Update(conv with { SnapshotJson = latest, UpdatedAt = SqliteUtil.NowMs() });
        }

        Publish(new AuditChangedEvent(conversationId));
    }

    private async Task RunTurnCoreAsync(
        Conversation conv,
        string text,
        ProviderProfile profile,
        string apiKey,
        IReadOnlyList<MessageReference> references,
        IReadOnlyList<AttachmentInput> attachments,
        CancellationToken cancellationToken)
    {
        var userBlocks = PromptComposer.BuildUserBlocks(text, references, attachments);
        var userMessage = conversations.AppendMessage(conv.Id, MessageRole.User, MessageStatus.Complete, userBlocks, profile.Id);
        PublishMessage(userMessage);

        var assistant = conversations.AppendMessage(conv.Id, MessageRole.Assistant, MessageStatus.Streaming, [], profile.Id);
        PublishMessage(assistant);

        var newTitle = conv.Title == PromptComposer.DefaultTitle && !string.IsNullOrWhiteSpace(text)
            ? PromptComposer.MakeTitle(text)
            : conv.Title;
        var updatedConv = conv with
        {
            Title = newTitle,
            ProviderId = profile.Id,
            UpdatedAt = SqliteUtil.NowMs(),
        };
        conversations.Update(updatedConv);
        Publish(new ConversationChangedEvent(updatedConv));

        var pathGuard = CreatePathGuard(updatedConv);
        var userChatMessage = _composer.BuildUserChatMessage(text, references, attachments, pathGuard);

        await ExecuteTurnAsync(updatedConv, assistant, userMessage.Seq, profile, apiKey, userChatMessage, cancellationToken);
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
        RegisterActive(conv.Id, linked);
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
            UnregisterActive(conv.Id, linked);
            DisposeAll(disposables);
            _messageLocks.TryRemove(assistant.Id, out _);
        }
    }

    private async Task RunBuiltTurnAsync(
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
            _messageLocks.TryRemove(state.Assistant.Id, out _);
        }
    }

    private async Task<BuiltAgent> BuildAgentAsync(
        Conversation conv,
        ProviderProfile profile,
        string apiKey,
        List<IDisposable> disposables,
        CancellationToken cancellationToken)
    {
        var pathGuard = CreatePathGuard(conv);
        var workspace = conv.WorkspaceId is null ? null : workspaces.Get(conv.WorkspaceId);
        var enabledGroups = conv.EnabledToolGroups is { Count: > 0 }
            ? new HashSet<string>(conv.EnabledToolGroups, StringComparer.OrdinalIgnoreCase)
            : ToolGroups.DefaultFor(conv.Mode);
        var templateList = conv.Mode == AppMode.Work ? (templates?.List() ?? []) : [];
        var providerOverrides = LoadProviderOverrides(templateList, profile.Id);
        var skillDirectories = conv.Mode == AppMode.Work ? CollectSkillDirectories(workspace?.RootPath) : [];
        var sessionAllowSnapshot = GetSessionAllowSnapshot(conv.Id);
        var todoProvider = new TodoProvider();
        var modeProvider = new AgentModeProvider(new AgentModeProviderOptions());

        var context = new AgentBuildContext
        {
            ConversationId = conv.Id,
            Mode = conv.Mode,
            Profile = profile,
            ApiKey = apiKey,
            PathGuard = pathGuard,
            ToolPolicies = toolPolicies,
            EnabledToolGroups = enabledGroups,
            Captures = captures,
            Notes = notes,
            Todos = todos,
            Conversations = conversations,
            Clipboard = clipboard,
            Secrets = secrets,
            SearchConfig = settings.GetSearchConfig(),
            Mcp = conv.Mode == AppMode.Work ? mcp : null,
            Templates = templateList,
            ProviderOverrides = providerOverrides,
            SkillDirectories = skillDirectories,
            SessionAllowTools = sessionAllowSnapshot,
            TodoProvider = todoProvider,
            ModeProvider = modeProvider,
            RequestCardAsync = (title, json, ct) => RequestCardAsync(conv.Id, title, json, ct),
            NotifyDataChanged = kind => Publish(new DataChangedEvent(kind)),
            RegisterDisposable = d => disposables.Add(d),
            Logger = logger,
        };

        var agent = agentBuilder(context);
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
                logger?.LogWarning(ex, "对话 {ConversationId} 快照反序列化失败，已重置会话上下文。", conv.Id);
                agentSession = await agent.CreateSessionAsync(cancellationToken);
                snapshotReset = true;
            }
        }

        return new BuiltAgent(agent, agentSession, todoProvider, modeProvider, snapshotReset);
    }

    private async Task DriveAsync(TurnState state, ChatMessage input, CancellationToken cancellationToken)
    {
        _currentAssistants[state.Conversation.Id] = state.Assistant;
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
            _currentAssistants.TryRemove(state.Conversation.Id, out _);
        }
    }

    private void ProcessUpdate(TurnState state, AgentResponseUpdate update)
    {
        var forceEmit = false;
        var auditDirty = false;
        lock (GetMessageLock(state.Assistant.Id))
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
            Publish(new AuditChangedEvent(state.Conversation.Id));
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
            var argsJson = SerializeArgs(call?.Arguments);
            var reqJson = JsonSerializer.Serialize(request, AIJsonUtilities.DefaultOptions);
            pendingEntries.Add(new ApprovalEntry(
                NewId(),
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

        lock (GetMessageLock(state.Assistant.Id))
        {
            state.Assistant = state.Assistant with { Status = MessageStatus.WaitingApproval };
            conversations.PauseTurnForApproval(state.Assistant, snapshotJson, pendingEntries, approvals);
            PublishMessage(state.Assistant);
        }

        if (state.Conversation.Mode == AppMode.Work)
        {
            await PublishHarnessStateAsync(state, cancellationToken);
        }

        Publish(new AuditChangedEvent(state.Conversation.Id));
    }

    private async Task CompleteTurnAsync(TurnState state, CancellationToken cancellationToken)
    {
        var snapshot = await state.Agent.SerializeSessionAsync(state.AgentSession, cancellationToken: cancellationToken);
        var snapshotJson = snapshot.GetRawText();
        lock (GetMessageLock(state.Assistant.Id))
        {
            state.Assistant = state.Assistant with { Status = MessageStatus.Complete };
            conversations.CompleteTurn(state.Assistant, state.UserMessageSeq, snapshotJson);
            PublishMessage(state.Assistant);
        }

        if (state.Conversation.Mode == AppMode.Work)
        {
            await PublishHarnessStateAsync(state, cancellationToken);
        }
    }

    private void RollBackTurn(TurnState state, Exception? error, bool canceled)
    {
        ExpirePendingCards(state.Assistant);
        lock (GetMessageLock(state.Assistant.Id))
        {
            foreach (var block in state.Assistant.Blocks.Where(b => b.Kind == BlockKind.ToolCall && b.Status == "running"))
            {
                block.Status = "interrupted";
            }

            if (error is not null)
            {
                state.Assistant.Blocks.Add(new MessageBlock { Kind = BlockKind.Error, ErrorMessage = error.Message });
            }

            state.Assistant = state.Assistant with { Status = canceled ? MessageStatus.Interrupted : MessageStatus.Failed };
            conversations.UpdateMessage(state.Assistant);
            PublishMessage(state.Assistant);
        }

        Publish(new AuditChangedEvent(state.Conversation.Id));
    }

    private void FailOrInterruptMessage(MessageEntry assistant, Exception? error, bool canceled)
    {
        lock (GetMessageLock(assistant.Id))
        {
            if (error is not null)
            {
                assistant.Blocks.Add(new MessageBlock { Kind = BlockKind.Error, ErrorMessage = error.Message });
            }

            assistant = assistant with { Status = canceled ? MessageStatus.Interrupted : MessageStatus.Failed };
            conversations.UpdateMessage(assistant);
            PublishMessage(assistant);
        }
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
            Publish(new HarnessStateEvent(state.Conversation.Id, harness.Mode, harness.Todos));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            logger?.LogDebug(ex, "读取对话 {ConversationId} 的 Harness 状态失败。", state.Conversation.Id);
        }
    }

    private void AppendText(TurnState state, string chunk)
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
            ArgsJson = SerializeArgs(call.Arguments),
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
            ArgsJson = SerializeArgs(call?.Arguments),
            Decision = "pending",
            Status = "pending",
        });
    }

    private void AddNotice(TurnState state, string text)
    {
        lock (GetMessageLock(state.Assistant.Id))
        {
            state.Assistant.Blocks.Add(new MessageBlock { Kind = BlockKind.Text, Text = text + "\n\n" });
        }
    }

    private void Emit(TurnState state, bool force)
    {
        lock (GetMessageLock(state.Assistant.Id))
        {
            if (force)
            {
                conversations.UpdateMessage(state.Assistant);
            }

            state.TextDirty = false;
            state.LastEmitUtc = DateTime.UtcNow;
            PublishMessage(state.Assistant);
        }
    }

    private (ProviderProfile Profile, string ApiKey) ResolveProvider(Conversation conv, string? requestedId)
    {
        var targetId = requestedId ?? conv.ProviderId;
        ProviderProfile? profile = null;
        if (!string.IsNullOrWhiteSpace(targetId))
        {
            profile = providers.Get(targetId);
        }

        profile ??= providers.GetDefault() ?? providers.List().FirstOrDefault();
        if (profile is null)
        {
            throw new InvalidOperationException("尚未配置模型，请先在设置 → 模型中添加。");
        }

        var apiKey = providers.GetApiKey(profile.Id);
        return (profile, apiKey);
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
            var profile = providers.Get(id!);
            if (profile is null)
            {
                continue;
            }

            if (providers.TryGetApiKey(profile.Id, out var key, out var keyErr))
            {
                map[profile.Id] = (profile, key);
            }
            else if (!string.IsNullOrWhiteSpace(keyErr))
            {
                logger?.LogWarning("加载子代理提供方 {ProviderName} 的密钥失败：{Error}", profile.Name, keyErr);
            }
        }

        return map;
    }

    private PathGuard CreatePathGuard(Conversation conv)
    {
        var workspace = conv.WorkspaceId is null ? null : workspaces.Get(conv.WorkspaceId);
        var root = workspace?.RootPath ?? settings.GetDefaultWorkingDirectory();
        return new PathGuard(root, settings.GetWhitelistDirectories());
    }

    private List<string> CollectSkillDirectories(string? workspaceRoot)
    {
        var dirs = new List<string>();
        var appSkills = AppPaths.SkillsDirectory(dataRoot);
        if (Directory.Exists(appSkills))
        {
            dirs.Add(appSkills);
        }

        foreach (var extra in settings.Get(SettingKeys.ExtraSkillDirectories, new List<string>()))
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

    private HashSet<string>? GetSessionAllowSnapshot(string conversationId)
    {
        if (!_sessionAllow.TryGetValue(conversationId, out var set))
        {
            return null;
        }

        lock (set)
        {
            return set.Count == 0 ? null : new HashSet<string>(set, StringComparer.Ordinal);
        }
    }

    private void TryWhitelistReadApproval(Conversation conv, ApprovalEntry approval)
    {
        if (approval.ToolName is not ("list_dir" or "glob" or "grep" or "read_file"))
        {
            return;
        }

        try
        {
            var args = ParseArguments(approval.ArgsJson);
            var guard = CreatePathGuard(conv);
            foreach (var rawPath in PathGuard.ExtractPaths(approval.ToolName, args))
            {
                var resolved = guard.Resolve(rawPath);
                var candidate = approval.ToolName == "read_file" ? Path.GetDirectoryName(resolved) : resolved;
                if (string.IsNullOrWhiteSpace(candidate))
                {
                    continue;
                }

                var normalized = PathGuard.Normalize(candidate);
                var normalizedDataRoot = PathGuard.Normalize(dataRoot);
                if (PathGuard.IsDiskRoot(normalized)
                    || PathGuard.IsWithin(normalized, normalizedDataRoot)
                    || PathGuard.IsWithin(normalizedDataRoot, normalized))
                {
                    continue;
                }

                settings.AddWhitelistDirectory(normalized);
            }
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "自动加入只读白名单失败：{ToolName}", approval.ToolName);
        }
    }

    private async Task<GateLease> AcquireRunGateAsync(string conversationId, CancellationToken cancellationToken)
    {
        var entry = RentGate(conversationId);
        var entered = false;
        try
        {
            entered = await entry.Semaphore.WaitAsync(0, cancellationToken);
            if (!entered)
            {
                throw new InvalidOperationException("该对话正在运行，请等待当前回合结束。");
            }

            return new GateLease(this, conversationId, entry);
        }
        catch
        {
            if (entered)
            {
                entry.Semaphore.Release();
            }

            ReturnGate(conversationId, entry);
            throw;
        }
    }

    private async Task<GateLease?> TryAcquireGateAsync(string conversationId)
    {
        var entry = RentGate(conversationId);
        if (!await entry.Semaphore.WaitAsync(0))
        {
            ReturnGate(conversationId, entry);
            return null;
        }

        return new GateLease(this, conversationId, entry);
    }

    private async Task<GateLease> AcquireEditGateAsync(string conversationId, CancellationToken cancellationToken)
    {
        var lease = await AcquireRunGateAsync(conversationId, cancellationToken);
        if (approvals.ListPending(conversationId).Count > 0)
        {
            lease.Dispose();
            throw new InvalidOperationException("该对话有待审批的操作，请先允许或拒绝。");
        }

        return lease;
    }

    private GateEntry RentGate(string conversationId)
    {
        lock (_locksGuard)
        {
            if (!_locks.TryGetValue(conversationId, out var entry))
            {
                entry = new GateEntry();
                _locks[conversationId] = entry;
            }

            entry.RefCount++;
            return entry;
        }
    }

    private void ReturnGate(string conversationId, GateEntry entry)
    {
        var dispose = false;
        lock (_locksGuard)
        {
            entry.RefCount--;
            if (entry.RefCount == 0 && _locks.TryGetValue(conversationId, out var current) && ReferenceEquals(current, entry))
            {
                _locks.Remove(conversationId);
                dispose = true;
            }
        }

        if (dispose)
        {
            entry.Semaphore.Dispose();
        }
    }

    private void RegisterActive(string conversationId, CancellationTokenSource cts)
    {
        lock (_activeLock)
        {
            _active[conversationId] = cts;
        }
    }

    private void UnregisterActive(string conversationId, CancellationTokenSource cts)
    {
        lock (_activeLock)
        {
            if (_active.TryGetValue(conversationId, out var current) && ReferenceEquals(current, cts))
            {
                _active.TryRemove(conversationId, out _);
            }
        }
    }

    private object GetMessageLock(string messageId) => _messageLocks.GetOrAdd(messageId, _ => new object());

    private void Publish(AppEvent appEvent) => events.Publish(appEvent);

    private void PublishMessage(MessageEntry source) => events.Publish(new MessageUpsertedEvent(CloneMessage(source)));

    private void DisposeAll(List<IDisposable> disposables)
    {
        foreach (var disposable in disposables)
        {
            try
            {
                disposable.Dispose();
            }
            catch (Exception ex)
            {
                logger?.LogDebug(ex, "释放回合资源失败。");
            }
        }

        disposables.Clear();
    }

    private static string SerializeArgs(IDictionary<string, object?>? arguments)
        => JsonSerializer.Serialize(arguments ?? new Dictionary<string, object?>(), JsonDefaults.Options);

    private static Dictionary<string, object?> ParseArguments(string json)
    {
        var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
        if (document.RootElement.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in document.RootElement.EnumerateObject())
            {
                dict[prop.Name] = prop.Value.Clone();
            }
        }

        return dict;
    }

    private static MessageEntry CloneMessage(MessageEntry source)
        => source with { Blocks = CloneBlocks(source.Blocks) };

    private static List<MessageBlock> CloneBlocks(List<MessageBlock> blocks)
        => blocks.Select(b => new MessageBlock
        {
            Kind = b.Kind,
            Text = b.Text,
            CallId = b.CallId,
            ToolName = b.ToolName,
            ToolRisk = b.ToolRisk,
            ArgsJson = b.ArgsJson,
            Result = b.Result,
            Status = b.Status,
            IsError = b.IsError,
            RequestId = b.RequestId,
            Decision = b.Decision,
            Scope = b.Scope,
            Reason = b.Reason,
            CardJson = b.CardJson,
            RefKind = b.RefKind,
            RefId = b.RefId,
            AttachmentId = b.AttachmentId,
            FileName = b.FileName,
            MediaType = b.MediaType,
            StoredPath = b.StoredPath,
            ErrorMessage = b.ErrorMessage,
        }).ToList();

    private static string NewId() => Guid.NewGuid().ToString("N");

    private sealed record BuiltAgent(
        AIAgent Agent,
        AgentSession AgentSession,
        TodoProvider TodoProvider,
        AgentModeProvider ModeProvider,
        bool SnapshotReset);

    private sealed class GateEntry
    {
        public SemaphoreSlim Semaphore { get; } = new(1, 1);
        public int RefCount { get; set; }
    }

    private sealed class GateLease(SessionEngine owner, string conversationId, GateEntry entry) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                entry.Semaphore.Release();
                owner.ReturnGate(conversationId, entry);
            }
        }
    }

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
