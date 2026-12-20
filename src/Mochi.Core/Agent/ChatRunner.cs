using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Mochi.Core.Data;
using Mochi.Core.Security;
using Mochi.Core.Tools;

namespace Mochi.Core.Agent;

public sealed partial class ChatRunner(
    SessionStore sessions,
    ApprovalStore approvals,
    SettingsService settings,
    ProviderStore providers,
    WorkspaceStore workspaces,
    MochiDataStore data,
    ClipboardService clipboard,
    ToolPolicyService toolPolicies,
    Func<AgentBuildContext, AIAgent> agentBuilder,
    SessionEventBus events,
    McpManager? mcp = null,
    AgentTemplateStore? templates = null)
{
    private const int MaxToolResultChars = 32_000;
    private readonly UserPromptBuilder _promptBuilder = new(data, sessions);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new();
    private readonly ConcurrentDictionary<string, object> _messageLocks = new();
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _active = new();
    private readonly ConcurrentDictionary<string, MessageRecord> _currentAssistants = new();
    private readonly ConcurrentDictionary<string, PendingCard> _pendingCards = new();
    private readonly object _activeLock = new();

    public void ForgetSession(string sessionId)
    {
        lock (_activeLock)
        {
            _active.TryRemove(sessionId, out _);
        }

        _currentAssistants.TryRemove(sessionId, out _);
        if (_locks.TryGetValue(sessionId, out var gate) && gate.CurrentCount > 0)
        {
            _locks.TryRemove(sessionId, out _);
        }
    }

    private (string Id, ProviderProfile Profile) ResolveProfile(SessionRecord session, string? requestedId)
    {
        var configuredId = requestedId ?? session.LastModelProfileId ?? settings.GetDefaultModelProfileId();
        if (string.IsNullOrEmpty(configuredId))
        {
            throw new InvalidOperationException("尚未配置模型，请先在设置中添加模型配置");
        }

        if (providers.Get(configuredId) is { } configured)
        {
            return (configuredId, configured);
        }

        var fallbackId = settings.GetDefaultModelProfileId();
        if (!string.IsNullOrEmpty(fallbackId) && fallbackId != configuredId && providers.Get(fallbackId) is { } fallback)
        {
            return (fallbackId, fallback);
        }

        throw new InvalidOperationException("模型配置不存在");
    }

    public async Task RunTurnAsync(
        string sessionId,
        AgentMode mode,
        string text,
        string? profileId = null,
        IReadOnlyList<MessageReference>? references = null,
        IReadOnlyList<AttachmentInput>? attachments = null,
        CancellationToken cancellationToken = default)
    {
        var gate = await AcquireEditGateAsync(sessionId, cancellationToken);
        try
        {
            var session = sessions.GetSession(sessionId) ?? throw new InvalidOperationException("会话不存在");
            var resolvedProfile = ResolveProfile(session, profileId);
            await RunTurnCoreAsync(
                session,
                mode,
                text,
                resolvedProfile.Id,
                resolvedProfile.Profile,
                references ?? [],
                attachments ?? [],
                cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task RunTurnCoreAsync(
        SessionRecord session,
        AgentMode mode,
        string text,
        string resolvedProfileId,
        ProviderProfile profile,
        IReadOnlyList<MessageReference> referenceList,
        IReadOnlyList<AttachmentInput> attachmentList,
        CancellationToken cancellationToken)
    {
        var now = SqliteUtil.NowMs();
        var userSeq = sessions.GetNextSeq(session.Id);
        var userMessage = new MessageRecord
        {
            Id = NewId(),
            SessionId = session.Id,
            Seq = userSeq,
            Role = MessageRole.User,
            Blocks = UserPromptBuilder.BuildUserBlocks(text, referenceList, attachmentList),
            Status = MessageStatus.Complete,
            CreatedAt = now,
        };
        sessions.InsertMessage(userMessage);
        PublishMessage(userMessage);

        var assistant = new MessageRecord
        {
            Id = NewId(),
            SessionId = session.Id,
            Seq = userSeq + 1,
            Role = MessageRole.Assistant,
            Status = MessageStatus.Streaming,
            CreatedAt = now,
            ModelProfileId = resolvedProfileId,
        };
        sessions.InsertMessage(assistant);
        PublishMessage(assistant);

        session.LastModelProfileId = resolvedProfileId;
        session.UpdatedAt = now;
        if (session.Title == UserPromptBuilder.DefaultTitle && !string.IsNullOrWhiteSpace(text))
        {
            session.Title = UserPromptBuilder.MakeTitle(text);
        }

        sessions.UpdateSession(session);
        Publish(new SessionChangedEvent(session));

        var workspace = session.WorkspaceId is null ? null : workspaces.Get(session.WorkspaceId);
        var userChatMessage = _promptBuilder.BuildUserChatMessage(
            text,
            referenceList,
            attachmentList,
            workspace?.RootPath ?? settings.GetDefaultWorkingDirectory());

        await ExecuteTurnAsync(session, assistant, userSeq, mode, profile, resolvedProfileId, userChatMessage, cancellationToken);
    }

    public async Task ResolveApprovalAsync(
        string sessionId,
        string requestId,
        ApprovalDecision decision,
        ApprovalScope scope,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var gate = await AcquireRunGateAsync(sessionId, cancellationToken);
        try
        {
            var approval = approvals.GetPending(requestId) ?? throw new InvalidOperationException("审批请求不存在或已处理");
            if (approval.SessionId != sessionId)
            {
                throw new InvalidOperationException("审批请求不属于当前会话");
            }

            var assistant = sessions.GetMessage(approval.MessageId) ?? throw new InvalidOperationException("待审批的消息不存在");
            var session = sessions.GetSession(sessionId) ?? throw new InvalidOperationException("会话不存在");
            var resolvedProfile = ResolveProfile(session, null);
            var effectiveScope = decision == ApprovalDecision.Denied && scope == ApprovalScope.Session ? ApprovalScope.Once : scope;
            var request = JsonSerializer.Deserialize<ToolApprovalRequestContent>(approval.RequestJson, AIJsonUtilities.DefaultOptions)
                ?? throw new InvalidOperationException("审批请求数据损坏");

            AIContent responseContent = (decision, effectiveScope) switch
            {
                (ApprovalDecision.Approved, ApprovalScope.Session or ApprovalScope.Always) => request.CreateAlwaysApproveToolResponse(reason),
                _ => request.CreateResponse(decision == ApprovalDecision.Approved, reason),
            };

            // 先完成 Agent 构建与会话反序列化（纯读取），成功后再落库审批副作用，防止构建失败污染策略与审批状态。
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            RegisterActive(sessionId, linked);
            var disposables = new List<IDisposable>();
            BuiltAgent built;
            try
            {
                built = await BuildAgentAsync(session, approval.Mode, resolvedProfile.Profile, resolvedProfile.Id, disposables, linked.Token);
            }
            catch (OperationCanceledException)
            {
                UnregisterActive(sessionId, linked);
                DisposeAll(disposables);
                FailOrInterruptMessage(assistant, session, null, canceled: true);
                return;
            }
            catch (Exception ex)
            {
                UnregisterActive(sessionId, linked);
                DisposeAll(disposables);
                FailOrInterruptMessage(assistant, session, ex, canceled: false);
                return;
            }

            try
            {
                if (decision == ApprovalDecision.Approved && effectiveScope == ApprovalScope.Always)
                {
                    toolPolicies.SetOverride(approval.ToolName, ToolPolicyKind.Allow);
                    AddWhitelistForReadApproval(session, approval);
                }
                else if (decision == ApprovalDecision.Denied && effectiveScope == ApprovalScope.Always)
                {
                    toolPolicies.SetOverride(approval.ToolName, ToolPolicyKind.Deny);
                }

                approvals.Decide(requestId, decision, effectiveScope, reason);
                lock (GetMessageLock(assistant.Id))
                {
                    var block = assistant.Blocks.FirstOrDefault(item => item.Kind == BlockKind.ApprovalRequest && item.RequestId == requestId);
                    if (block is not null)
                    {
                        block.Decision = decision == ApprovalDecision.Approved ? "approved" : "denied";
                        block.Scope = effectiveScope.ToString().ToLowerInvariant();
                        block.Reason = reason;
                    }

                    assistant.Status = MessageStatus.Streaming;
                    sessions.UpdateMessage(assistant);
                    PublishMessage(assistant);
                }

                var state = new TurnState(session, assistant, built.Agent, built.AgentSession, built.TodoProvider, built.ModeProvider, assistant.Seq - 1, approval.Mode, resolvedProfile.Id);
                if (built.SnapshotReset)
                {
                    AddSystemNotice(state, "提示：之前的会话快照与当前模型/版本不兼容，已开启新的会话上下文。");
                }

                if (approval.Mode == AgentMode.Work)
                {
                    await PublishHarnessStateAsync(state);
                }

                try
                {
                    await DriveAsync(state, new ChatMessage(ChatRole.User, [responseContent]), linked.Token);
                }
                catch (OperationCanceledException)
                {
                    RollBackTurn(state, null, canceled: true);
                }
                catch (Exception ex)
                {
                    RollBackTurn(state, ex, canceled: false);
                }
            }
            finally
            {
                UnregisterActive(sessionId, linked);
                DisposeAll(disposables);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task ExecuteTurnAsync(
        SessionRecord session,
        MessageRecord assistant,
        int userSeq,
        AgentMode mode,
        ProviderProfile profile,
        string resolvedProfileId,
        ChatMessage userChatMessage,
        CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        RegisterActive(session.Id, linked);
        var disposables = new List<IDisposable>();
        try
        {
            BuiltAgent built;
            try
            {
                built = await BuildAgentAsync(session, mode, profile, resolvedProfileId, disposables, linked.Token);
            }
            catch (OperationCanceledException)
            {
                FailOrInterruptMessage(assistant, session, null, canceled: true);
                return;
            }
            catch (Exception ex)
            {
                FailOrInterruptMessage(assistant, session, ex, canceled: false);
                return;
            }

            var state = new TurnState(session, assistant, built.Agent, built.AgentSession, built.TodoProvider, built.ModeProvider, userSeq, mode, resolvedProfileId);
            if (built.SnapshotReset)
            {
                AddSystemNotice(state, "提示：之前的会话快照与当前模型/版本不兼容，已开启新的会话上下文。");
            }

            if (mode == AgentMode.Work)
            {
                await PublishHarnessStateAsync(state);
            }

            try
            {
                await DriveAsync(state, userChatMessage, linked.Token);
            }
            catch (OperationCanceledException)
            {
                RollBackTurn(state, null, canceled: true);
            }
            catch (Exception ex)
            {
                RollBackTurn(state, ex, canceled: false);
            }
        }
        finally
        {
            UnregisterActive(session.Id, linked);
            DisposeAll(disposables);
        }
    }

    public async Task CancelTurnAsync(string sessionId)
    {
        CancellationTokenSource? active;
        lock (_activeLock)
        {
            _active.TryGetValue(sessionId, out active);
            if (active is not null)
            {
                foreach (var pending in _pendingCards.Values.Where(card => card.SessionId == sessionId))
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

        var gate = _locks.GetOrAdd(sessionId, _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(0))
        {
            return;
        }

        try
        {
            var pending = approvals.GetPendingForSession(sessionId);
            if (pending.Count == 0)
            {
                return;
            }

            var assistant = sessions.GetMessage(pending[0].MessageId);
            approvals.CancelPendingForSession(sessionId);
            if (assistant is not null)
            {
                lock (GetMessageLock(assistant.Id))
                {
                    foreach (var block in assistant.Blocks.Where(item => item.Kind == BlockKind.ApprovalRequest && item.Decision == "pending"))
                    {
                        block.Decision = "expired";
                    }

                    assistant.Status = MessageStatus.Interrupted;
                    sessions.UpdateMessage(assistant);
                    PublishMessage(assistant);
                }
            }

            sessions.RestoreLatestCompletedSnapshot(sessionId);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<SemaphoreSlim> AcquireRunGateAsync(string sessionId, CancellationToken cancellationToken)
    {
        var gate = _locks.GetOrAdd(sessionId, _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(0, cancellationToken))
        {
            throw new InvalidOperationException("该会话正在运行，请等待当前回合结束");
        }

        return gate;
    }

    private async Task<SemaphoreSlim> AcquireEditGateAsync(string sessionId, CancellationToken cancellationToken)
    {
        var gate = await AcquireRunGateAsync(sessionId, cancellationToken);
        if (approvals.GetPendingForSession(sessionId).Count > 0)
        {
            gate.Release();
            throw new InvalidOperationException("该会话有待审批的操作，请先允许或拒绝");
        }

        return gate;
    }

    private async Task<BuiltAgent> BuildAgentAsync(
        SessionRecord session,
        AgentMode mode,
        ProviderProfile profile,
        string profileId,
        List<IDisposable> disposables,
        CancellationToken cancellationToken)
    {
        var workspace = session.WorkspaceId is null ? null : workspaces.Get(session.WorkspaceId);
        var workingRoot = workspace?.RootPath ?? settings.GetDefaultWorkingDirectory();
        var searchConfig = settings.GetSearchConfig();
        var webSearch = mode == AgentMode.Work && searchConfig.Enabled ? new WebSearchService(searchConfig) : null;
        var skillDirectories = CollectSkillDirectories(workspace?.RootPath);
        var todoProvider = new TodoProvider();
        var modeProvider = new AgentModeProvider(new AgentModeProviderOptions());

        var context = new AgentBuildContext
        {
            SessionId = session.Id,
            Mode = mode,
            Profile = profile,
            ApiKey = providers.GetApiKey(profileId),
            WorkingRoot = workingRoot,
            DataRoot = settings.DataRoot,
            ToolPolicies = toolPolicies,
            Data = data,
            Sessions = sessions,
            Clipboard = clipboard,
            PathPolicy = new PathPolicy(workingRoot, settings.GetWhitelistDirectories()),
            TodoProvider = todoProvider,
            ModeProvider = modeProvider,
            WebSearch = webSearch,
            McpTools = mode == AgentMode.Work ? (mcp?.Tools ?? []) : [],
            McpAutoAllowTools = mode == AgentMode.Work ? mcp?.AutoAllowTools : null,
            Templates = mode == AgentMode.Work ? (templates?.List() ?? []) : [],
            SkillDirectories = skillDirectories,
            RequestCard = (title, questionsJson, ct) => RequestCardAsync(session.Id, title, questionsJson, ct),
            RegisterDisposable = disposable => disposables.Add(disposable),
        };
        var agent = agentBuilder(context);
        var snapshot = sessions.GetSnapshot(session.Id);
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
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested && exception is JsonException or InvalidOperationException or NotSupportedException or ArgumentException)
            {
                agentSession = await agent.CreateSessionAsync(cancellationToken);
                snapshotReset = true;
            }
        }

        return new BuiltAgent(agent, agentSession, todoProvider, modeProvider, snapshotReset);
    }

    private List<string> CollectSkillDirectories(string? workspaceRoot)
    {
        var skillDirectories = new List<string>();
        var appSkills = MochiPaths.SkillsDirectory(settings.DataRoot);
        if (Directory.Exists(appSkills))
        {
            skillDirectories.Add(appSkills);
        }

        foreach (var extra in settings.Get(SettingKeys.ExtraSkillDirectories, new List<string>()))
        {
            if (!string.IsNullOrWhiteSpace(extra) && Directory.Exists(extra))
            {
                skillDirectories.Add(extra);
            }
        }

        if (!string.IsNullOrWhiteSpace(workspaceRoot))
        {
            foreach (var relative in new[] { ".agents/skills", "skills" })
            {
                var directory = Path.Combine(workspaceRoot, relative);
                if (Directory.Exists(directory))
                {
                    skillDirectories.Add(directory);
                }
            }
        }

        return skillDirectories;
    }

    private async Task DriveAsync(TurnState state, ChatMessage input, CancellationToken cancellationToken)
    {
        _currentAssistants[state.Session.Id] = state.Assistant;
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
            _currentAssistants.TryRemove(state.Session.Id, out _);
        }
    }

    private void ProcessUpdate(TurnState state, AgentResponseUpdate update)
    {
        var forceEmit = false;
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
                        break;
                    case FunctionResultContent result:
                        AddToolResult(state, result);
                        forceEmit = true;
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
    }

    private async Task PersistApprovalPauseAsync(TurnState state, CancellationToken cancellationToken)
    {
        var snapshot = await state.Agent.SerializeSessionAsync(state.AgentSession, cancellationToken: cancellationToken);
        var snapshotJson = snapshot.GetRawText();
        lock (GetMessageLock(state.Assistant.Id))
        {
            state.Assistant.Status = MessageStatus.WaitingApproval;
            var primary = state.PendingApprovals[0];
            var call = primary.ToolCall as FunctionCallContent;
            var args = SerializeArgs(call?.Arguments);
            sessions.PauseTurnForApproval(
                state.Assistant,
                primary.RequestId,
                call?.Name ?? "",
                args,
                JsonSerializer.Serialize(primary, AIJsonUtilities.DefaultOptions),
                state.Mode,
                snapshotJson);
        }

        foreach (var extra in state.PendingApprovals.Skip(1))
        {
            var call = extra.ToolCall as FunctionCallContent;
            approvals.AddPending(
                state.Session.Id,
                state.Assistant.Id,
                extra.RequestId,
                call?.Name ?? "",
                SerializeArgs(call?.Arguments),
                JsonSerializer.Serialize(extra, AIJsonUtilities.DefaultOptions),
                state.Mode);
        }

        state.Session.UpdatedAt = SqliteUtil.NowMs();
        sessions.UpdateSession(state.Session);
        Emit(state, force: true);
        Publish(new SessionChangedEvent(state.Session));
    }

    private async Task CompleteTurnAsync(TurnState state, CancellationToken cancellationToken)
    {
        var snapshot = await state.Agent.SerializeSessionAsync(state.AgentSession, cancellationToken: cancellationToken);
        var json = snapshot.GetRawText();
        lock (GetMessageLock(state.Assistant.Id))
        {
            state.Assistant.Status = MessageStatus.Complete;
            sessions.CompleteTurn(state.Assistant, state.UserMessageSeq, json);
        }

        state.Session.UpdatedAt = SqliteUtil.NowMs();
        sessions.UpdateSession(state.Session);
        Emit(state, force: true);
        Publish(new SessionChangedEvent(state.Session));
        await PublishHarnessStateAsync(state);
    }

    private void RollBackTurn(TurnState state, Exception? exception, bool canceled)
    {
        FailOrInterruptMessage(state.Assistant, state.Session, exception, canceled);
        state.LastEmitUtc = DateTime.UtcNow;
        state.TextDirty = false;
    }

    private void FailOrInterruptMessage(MessageRecord assistant, SessionRecord session, Exception? exception, bool canceled)
    {
        approvals.CancelPendingForSession(session.Id);
        ExpirePendingCards(assistant);
        lock (GetMessageLock(assistant.Id))
        {
            if (exception is not null)
            {
                assistant.Blocks.Add(new MessageBlock { Kind = BlockKind.Error, ErrorMessage = exception.Message });
            }

            assistant.Status = canceled ? MessageStatus.Interrupted : MessageStatus.Failed;
            sessions.UpdateMessage(assistant);
            sessions.RestoreLatestCompletedSnapshot(session.Id);
            PublishMessage(assistant);
        }
    }

    private void AddSystemNotice(TurnState state, string text)
    {
        lock (GetMessageLock(state.Assistant.Id))
        {
            state.Assistant.Blocks.Add(new MessageBlock { Kind = BlockKind.Error, ErrorMessage = text });
        }
    }

    private static void AppendText(TurnState state, string delta)
    {
        var blocks = state.Assistant.Blocks;
        if (blocks.Count > 0 && blocks[^1].Kind == BlockKind.Text)
        {
            blocks[^1].Text = (blocks[^1].Text ?? "") + delta;
        }
        else
        {
            blocks.Add(new MessageBlock { Kind = BlockKind.Text, Text = delta });
        }

        state.TextDirty = true;
    }

    private static void AddToolCall(TurnState state, FunctionCallContent call)
    {
        var args = SerializeArgs(call.Arguments);
        var existing = state.Assistant.Blocks.FirstOrDefault(item => item.Kind == BlockKind.ToolCall && item.CallId == call.CallId);
        if (existing is null)
        {
            state.Assistant.Blocks.Add(new MessageBlock { Kind = BlockKind.ToolCall, CallId = call.CallId, ToolName = call.Name, ArgsJson = args, Status = "running" });
        }
        else
        {
            existing.ToolName = call.Name;
            existing.ArgsJson = args;
            existing.Status = "running";
        }
    }

    private static void AddToolResult(TurnState state, FunctionResultContent result)
    {
        var text = result.Result switch
        {
            null => "",
            string value => value,
            JsonElement element => element.ValueKind == JsonValueKind.String ? element.GetString() ?? "" : element.GetRawText(),
            _ => JsonSerializer.Serialize(result.Result, JsonDefaults.Options),
        };
        text = ToolText.Truncate(text, MaxToolResultChars);
        var isError = result.Exception is not null || text.StartsWith("Tool call invocation rejected", StringComparison.Ordinal);
        state.Assistant.Blocks.Add(new MessageBlock { Kind = BlockKind.ToolResult, CallId = result.CallId, Result = text, IsError = isError });
        var call = state.Assistant.Blocks.FirstOrDefault(item => item.Kind == BlockKind.ToolCall && item.CallId == result.CallId);
        if (call is not null)
        {
            call.Status = "done";
        }
    }

    private static void AddApprovalRequest(TurnState state, ToolApprovalRequestContent request)
    {
        if (state.PendingApprovals.Any(item => item.RequestId == request.RequestId))
        {
            return;
        }

        state.PendingApprovals.Add(request);
        var call = request.ToolCall as FunctionCallContent;
        if (!state.Assistant.Blocks.Any(item => item.Kind == BlockKind.ApprovalRequest && item.RequestId == request.RequestId))
        {
            state.Assistant.Blocks.Add(new MessageBlock
            {
                Kind = BlockKind.ApprovalRequest,
                RequestId = request.RequestId,
                CallId = call?.CallId,
                ToolName = call?.Name,
                ArgsJson = SerializeArgs(call?.Arguments),
                Decision = "pending",
            });
        }
    }

    private void Emit(TurnState state, bool force)
    {
        var now = DateTime.UtcNow;
        if (!force && (now - state.LastEmitUtc).TotalMilliseconds < 50)
        {
            return;
        }

        state.LastEmitUtc = now;
        state.TextDirty = false;
        lock (GetMessageLock(state.Assistant.Id))
        {
            PublishMessage(state.Assistant);
        }
    }

    private void PublishMessage(MessageRecord message) => Publish(new MessageUpsertedEvent(CloneMessage(message)));

    private void Publish(SessionEvent sessionEvent) => events.Publish(sessionEvent);

    public async Task<HarnessState> GetHarnessStateAsync(string sessionId, AgentMode mode, CancellationToken cancellationToken = default)
    {
        if (mode != AgentMode.Work)
        {
            return new HarnessState("", []);
        }

        var gate = _locks.GetOrAdd(sessionId, _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(0, cancellationToken))
        {
            return new HarnessState("plan", []);
        }

        var disposables = new List<IDisposable>();
        try
        {
            var session = sessions.GetSession(sessionId);
            if (session is null)
            {
                return new HarnessState("plan", []);
            }

            ProviderProfile profile;
            string profileId;
            try
            {
                var resolvedProfile = ResolveProfile(session, null);
                profileId = resolvedProfile.Id;
                profile = resolvedProfile.Profile;
            }
            catch (InvalidOperationException)
            {
                return new HarnessState("plan", []);
            }

            var built = await BuildAgentAsync(session, mode, profile, profileId, disposables, cancellationToken);
            return await ReadHarnessStateAsync(built.AgentSession, built.TodoProvider, built.ModeProvider, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new HarnessState("plan", []);
        }
        finally
        {
            DisposeAll(disposables);
            gate.Release();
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

    private async Task PublishHarnessStateAsync(TurnState state)
    {
        if (state.Mode != AgentMode.Work)
        {
            return;
        }

        try
        {
            var harness = await ReadHarnessStateAsync(state.AgentSession, state.TodoProvider, state.ModeProvider, CancellationToken.None);
            Publish(new HarnessStateChangedEvent(state.Session.Id, harness.Mode, harness.Todos));
        }
        catch (Exception)
        {
            // Harness 状态仅作展示提示，不中断活跃回合。
        }
    }

    private void AddWhitelistForReadApproval(SessionRecord session, PendingApprovalRecord approval)
    {
        if (approval.ToolName is not ("list_dir" or "glob" or "grep" or "read_file"))
        {
            return;
        }

        try
        {
            var workspace = session.WorkspaceId is null ? null : workspaces.Get(session.WorkspaceId);
            var workingRoot = workspace?.RootPath ?? settings.GetDefaultWorkingDirectory();
            var policy = new PathPolicy(workingRoot, settings.GetWhitelistDirectories());
            var dataRoot = Path.GetFullPath(settings.DataRoot);
            var arguments = ParseArguments(approval.ArgsJson);
            foreach (var path in PathPolicy.ExtractPaths(approval.ToolName, arguments))
            {
                var resolved = policy.Resolve(path);
                if (policy.IsInsideAllowedRoots(resolved))
                {
                    continue;
                }

                var candidate = approval.ToolName == "read_file" || !Directory.Exists(resolved)
                    ? Path.GetDirectoryName(resolved)
                    : resolved;
                if (string.IsNullOrEmpty(candidate))
                {
                    continue;
                }

                var normalizedCandidate = Path.GetFullPath(candidate);
                var diskRoot = Path.GetPathRoot(normalizedCandidate);
                if (!string.IsNullOrEmpty(diskRoot)
                    && string.Equals(Path.TrimEndingDirectorySeparator(normalizedCandidate), Path.TrimEndingDirectorySeparator(diskRoot), StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (PathPolicy.IsWithin(normalizedCandidate, dataRoot) || PathPolicy.IsWithin(dataRoot, normalizedCandidate))
                {
                    continue;
                }

                settings.AddWhitelistDirectory(normalizedCandidate);
            }
        }
        catch (Exception)
        {
            // 白名单写入属于尽力而为，工具策略覆盖仍生效。
        }
    }

    private void RegisterActive(string sessionId, CancellationTokenSource cts)
    {
        lock (_activeLock)
        {
            _active[sessionId] = cts;
        }
    }

    private void UnregisterActive(string sessionId, CancellationTokenSource cts)
    {
        lock (_activeLock)
        {
            if (_active.TryGetValue(sessionId, out var current) && ReferenceEquals(current, cts))
            {
                _active.TryRemove(sessionId, out _);
            }
        }
    }

    private object GetMessageLock(string messageId) => _messageLocks.GetOrAdd(messageId, _ => new object());

    private static void DisposeAll(List<IDisposable> disposables)
    {
        foreach (var disposable in disposables)
        {
            try
            {
                disposable.Dispose();
            }
            catch (Exception)
            {
            }
        }

        disposables.Clear();
    }

    private static string SerializeArgs(IDictionary<string, object?>? arguments)
        => JsonSerializer.Serialize(arguments ?? new Dictionary<string, object?>(), JsonDefaults.Options);

    private static MessageRecord CloneMessage(MessageRecord source) => new()
    {
        Id = source.Id,
        SessionId = source.SessionId,
        Seq = source.Seq,
        Role = source.Role,
        Status = source.Status,
        CreatedAt = source.CreatedAt,
        ModelProfileId = source.ModelProfileId,
        MetaJson = source.MetaJson,
        Blocks = source.Blocks.Select(block => new MessageBlock
        {
            Kind = block.Kind,
            Text = block.Text,
            CallId = block.CallId,
            ToolName = block.ToolName,
            ArgsJson = block.ArgsJson,
            Result = block.Result,
            IsError = block.IsError,
            Status = block.Status,
            RequestId = block.RequestId,
            Decision = block.Decision,
            Scope = block.Scope,
            Reason = block.Reason,
            CardJson = block.CardJson,
            AttachmentId = block.AttachmentId,
            FileName = block.FileName,
            MediaType = block.MediaType,
            RefKind = block.RefKind,
            RefId = block.RefId,
            ErrorMessage = block.ErrorMessage,
        }).ToList(),
    };

    private static Dictionary<string, object?> ParseArguments(string json)
    {
        var arguments = new Dictionary<string, object?>(StringComparer.Ordinal);
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
        if (document.RootElement.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in document.RootElement.EnumerateObject())
            {
                arguments[property.Name] = property.Value.Clone();
            }
        }

        return arguments;
    }

    private static string NewId() => Guid.NewGuid().ToString("N");

    private sealed record BuiltAgent(
        AIAgent Agent,
        AgentSession AgentSession,
        TodoProvider TodoProvider,
        AgentModeProvider ModeProvider,
        bool SnapshotReset);

    private sealed class TurnState(
        SessionRecord session,
        MessageRecord assistant,
        AIAgent agent,
        AgentSession agentSession,
        TodoProvider todoProvider,
        AgentModeProvider modeProvider,
        int userMessageSeq,
        AgentMode mode,
        string profileId)
    {
        public SessionRecord Session { get; } = session;
        public MessageRecord Assistant { get; } = assistant;
        public AIAgent Agent { get; } = agent;
        public AgentSession AgentSession { get; } = agentSession;
        public TodoProvider TodoProvider { get; } = todoProvider;
        public AgentModeProvider ModeProvider { get; } = modeProvider;
        public int UserMessageSeq { get; } = userMessageSeq;
        public AgentMode Mode { get; } = mode;
        public string ProfileId { get; } = profileId;
        public List<ToolApprovalRequestContent> PendingApprovals { get; } = [];
        public DateTime LastEmitUtc { get; set; } = DateTime.MinValue;
        public bool TextDirty { get; set; }
    }
}
