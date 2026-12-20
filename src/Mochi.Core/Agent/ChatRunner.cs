using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Mochi.Core.Data;
using Mochi.Core.Security;
using Mochi.Core.Tools;

namespace Mochi.Core.Agent;

public sealed class ChatRunner(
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
    private const string DefaultTitle = "新对话";
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new();
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _active = new();
    private readonly ConcurrentDictionary<string, MessageRecord> _currentAssistants = new();
    private readonly ConcurrentDictionary<string, PendingCard> _pendingCards = new();
    private readonly TodoProvider _todoProvider = new();
    private readonly AgentModeProvider _modeProvider = new(new AgentModeProviderOptions());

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

    public async Task RunTurnAsync(string sessionId, AgentMode mode, string text, string? profileId = null, IReadOnlyList<MessageReference>? references = null, IReadOnlyList<AttachmentInput>? attachments = null, CancellationToken cancellationToken = default)
    {
        var gate = _locks.GetOrAdd(sessionId, _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(0, cancellationToken))
        {
            throw new InvalidOperationException("该会话正在运行，请等待当前回合结束");
        }

        try
        {
            if (approvals.GetPendingForSession(sessionId).Count > 0)
            {
                throw new InvalidOperationException("该会话有待审批的操作，请先允许或拒绝");
            }

            var session = sessions.GetSession(sessionId) ?? throw new InvalidOperationException("会话不存在");
            var resolvedProfile = ResolveProfile(session, profileId);
            var profile = resolvedProfile.Profile;
            var resolvedProfileId = resolvedProfile.Id;
            var now = SessionStore.NowMs();
            var userSeq = sessions.GetNextSeq(sessionId);
            var referenceList = references ?? [];
            var attachmentList = attachments ?? [];
            var userMessage = new MessageRecord
            {
                Id = NewId(),
                SessionId = sessionId,
                Seq = userSeq,
                Role = MessageRole.User,
                Blocks = BuildUserBlocks(text, referenceList, attachmentList),
                Status = MessageStatus.Complete,
                CreatedAt = now,
            };
            sessions.InsertMessage(userMessage);
            Publish(new MessageUpsertedEvent(userMessage));

            var assistant = new MessageRecord
            {
                Id = NewId(),
                SessionId = sessionId,
                Seq = userSeq + 1,
                Role = MessageRole.Assistant,
                Status = MessageStatus.Streaming,
                CreatedAt = now,
                ModelProfileId = resolvedProfileId,
            };
            sessions.InsertMessage(assistant);
            Publish(new MessageUpsertedEvent(assistant));

            session.LastModelProfileId = resolvedProfileId;
            session.UpdatedAt = now;
            if (session.Title == DefaultTitle && !string.IsNullOrWhiteSpace(text))
            {
                session.Title = MakeTitle(text);
                Publish(new SessionChangedEvent(session));
            }

            sessions.UpdateSession(session);

            AIAgent agent;
            AgentSession agentSession;
            try
            {
                (agent, agentSession) = await BuildAgentAsync(session, mode, profile, resolvedProfileId, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                FailTurn(assistant, session, ex);
                return;
            }

            var state = new TurnState(session, assistant, agent, agentSession, userSeq, mode, resolvedProfileId);
            var workspace = session.WorkspaceId is null ? null : workspaces.Get(session.WorkspaceId);
            var userChatMessage = BuildUserChatMessage(text, referenceList, attachmentList, workspace?.RootPath ?? settings.GetDefaultWorkingDirectory());
            if (mode == AgentMode.Work)
            {
                await PublishHarnessStateAsync(sessionId, mode, agentSession);
            }

            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _active[sessionId] = linked;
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
            finally
            {
                _active.TryRemove(sessionId, out _);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task ResolveApprovalAsync(string sessionId, string requestId, ApprovalDecision decision, ApprovalScope scope, string? reason = null, CancellationToken cancellationToken = default)
    {
        var gate = _locks.GetOrAdd(sessionId, _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(0, cancellationToken))
        {
            throw new InvalidOperationException("该会话正在运行，请等待当前回合结束");
        }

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
            var profileId = resolvedProfile.Id;
            var profile = resolvedProfile.Profile;
            var effectiveScope = decision == ApprovalDecision.Denied && scope == ApprovalScope.Session ? ApprovalScope.Once : scope;
            var request = JsonSerializer.Deserialize<ToolApprovalRequestContent>(approval.RequestJson, AIJsonUtilities.DefaultOptions)
                ?? throw new InvalidOperationException("审批请求数据损坏");

            if (decision == ApprovalDecision.Approved && effectiveScope == ApprovalScope.Always)
            {
                toolPolicies.SetOverride(approval.ToolName, ToolPolicyKind.Allow);
                AddWhitelistForReadApproval(session, approval);
            }
            else if (decision == ApprovalDecision.Denied && effectiveScope == ApprovalScope.Always)
            {
                toolPolicies.SetOverride(approval.ToolName, ToolPolicyKind.Deny);
            }

            AIContent responseContent = (decision, effectiveScope) switch
            {
                (ApprovalDecision.Approved, ApprovalScope.Session or ApprovalScope.Always) => request.CreateAlwaysApproveToolResponse(reason),
                _ => request.CreateResponse(decision == ApprovalDecision.Approved, reason),
            };

            approvals.Decide(requestId, decision, effectiveScope, reason);
            var block = assistant.Blocks.FirstOrDefault(item => item.Kind == BlockKind.ApprovalRequest && item.RequestId == requestId);
            if (block is not null)
            {
                block.Decision = decision == ApprovalDecision.Approved ? "approved" : "denied";
                block.Scope = effectiveScope.ToString().ToLowerInvariant();
                block.Reason = reason;
            }

            assistant.Status = MessageStatus.Streaming;
            sessions.UpdateMessage(assistant);
            Publish(new MessageUpsertedEvent(assistant));

            AIAgent agent;
            AgentSession agentSession;
            try
            {
                (agent, agentSession) = await BuildAgentAsync(session, approval.Mode, profile, profileId, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                FailTurn(assistant, session, ex);
                return;
            }

            var state = new TurnState(session, assistant, agent, agentSession, assistant.Seq - 1, approval.Mode, profileId);
            if (approval.Mode == AgentMode.Work)
            {
                await PublishHarnessStateAsync(sessionId, approval.Mode, agentSession);
            }

            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _active[sessionId] = linked;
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
            finally
            {
                _active.TryRemove(sessionId, out _);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task CancelTurnAsync(string sessionId)
    {
        if (_active.TryGetValue(sessionId, out var active))
        {
            foreach (var pending in _pendingCards.Values.Where(card => card.SessionId == sessionId))
            {
                pending.Completion.TrySetCanceled();
            }

            active.Cancel();
            return;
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
                foreach (var block in assistant.Blocks.Where(item => item.Kind == BlockKind.ApprovalRequest && item.Decision == "pending"))
                {
                    block.Decision = "expired";
                }

                assistant.Status = MessageStatus.Interrupted;
                sessions.UpdateMessage(assistant);
                Publish(new MessageUpsertedEvent(assistant));
            }

            sessions.RestoreLatestCompletedSnapshot(sessionId);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<SemaphoreSlim> AcquireEditGateAsync(string sessionId, CancellationToken cancellationToken)
    {
        var gate = _locks.GetOrAdd(sessionId, _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(0, cancellationToken))
        {
            throw new InvalidOperationException("该会话正在运行，请等待当前回合结束");
        }

        if (approvals.GetPendingForSession(sessionId).Count > 0)
        {
            gate.Release();
            throw new InvalidOperationException("该会话有待审批的操作，请先允许或拒绝");
        }

        return gate;
    }

    public async Task<string> UndoToBeforeUserMessageAsync(string sessionId, int userMessageSeq, CancellationToken cancellationToken = default)
    {
        var gate = await AcquireEditGateAsync(sessionId, cancellationToken);
        try
        {
            var session = sessions.GetSession(sessionId) ?? throw new InvalidOperationException("会话不存在");
            var message = sessions.GetMessages(sessionId).FirstOrDefault(item => item.Seq == userMessageSeq && item.Role == MessageRole.User)
                ?? throw new InvalidOperationException("找不到要撤销的用户消息");
            var text = string.Join("\n", message.Blocks.Where(block => block.Kind == BlockKind.Text).Select(block => block.Text));
            sessions.DeleteMessagesFromSeq(sessionId, userMessageSeq);
            sessions.DeleteTurnsFrom(sessionId, userMessageSeq);
            sessions.RestoreLatestCompletedSnapshot(sessionId);
            session.UpdatedAt = SessionStore.NowMs();
            sessions.UpdateSession(session);
            Publish(new SessionResetEvent(sessionId));
            Publish(new SessionChangedEvent(session));
            return text;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<SessionRecord> ForkFromMessageAsync(string sessionId, int messageSeq, CancellationToken cancellationToken = default)
    {
        var gate = await AcquireEditGateAsync(sessionId, cancellationToken);
        try
        {
            var source = sessions.GetSession(sessionId) ?? throw new InvalidOperationException("会话不存在");
            var messages = sessions.GetMessages(sessionId);
            var target = messages.FirstOrDefault(item => item.Seq == messageSeq) ?? throw new InvalidOperationException("消息不存在");
            int boundaryExclusive;
            List<TurnRecord> includedTurns;
            if (target.Role == MessageRole.User)
            {
                boundaryExclusive = target.Seq;
                includedTurns = sessions.GetTurns(sessionId).Where(turn => turn.UserMessageSeq < target.Seq).ToList();
            }
            else
            {
                if (target.Status != MessageStatus.Complete)
                {
                    throw new InvalidOperationException("只能从已完成的回复分叉");
                }

                var userSeq = messages.Where(item => item.Role == MessageRole.User && item.Seq < target.Seq).Select(item => item.Seq).DefaultIfEmpty(0).Max();
                if (userSeq <= 0)
                {
                    throw new InvalidOperationException("找不到对应的用户消息");
                }

                includedTurns = sessions.GetTurns(sessionId).Where(turn => turn.UserMessageSeq <= userSeq).ToList();
                if (includedTurns.All(turn => turn.UserMessageSeq != userSeq))
                {
                    throw new InvalidOperationException("这一轮尚未完成，不能分叉");
                }

                boundaryExclusive = target.Seq + 1;
            }

            var includedMessages = messages.Where(item => item.Seq < boundaryExclusive).ToList();
            var fork = sessions.CreateSession(source.Title + " · 分支", source.Origin, source.WorkspaceId);
            fork.LastModelProfileId = source.LastModelProfileId;
            sessions.UpdateSession(fork);
            CopyAttachmentFiles(sessionId, fork.Id, includedMessages);
            foreach (var message in includedMessages)
            {
                var clone = new MessageRecord
                {
                    Id = NewId(),
                    SessionId = fork.Id,
                    Seq = message.Seq,
                    Role = message.Role,
                    Blocks = JsonSerializer.Deserialize<List<MessageBlock>>(JsonSerializer.Serialize(message.Blocks, JsonDefaults.Options), JsonDefaults.Options) ?? [],
                    Status = message.Status,
                    CreatedAt = message.CreatedAt,
                    ModelProfileId = message.ModelProfileId,
                    MetaJson = message.MetaJson,
                };
                sessions.InsertMessage(clone);
            }

            foreach (var turn in includedTurns)
            {
                sessions.SaveTurn(fork.Id, turn.UserMessageSeq, turn.SnapshotJson);
            }

            sessions.SaveSnapshot(fork.Id, includedTurns.Count > 0 ? includedTurns[^1].SnapshotJson : null);
            Publish(new SessionChangedEvent(fork));
            return fork;
        }
        finally
        {
            gate.Release();
        }
    }

    private void CopyAttachmentFiles(string sourceSessionId, string targetSessionId, IReadOnlyList<MessageRecord> messages)
    {
        try
        {
            var sourceDirectory = MochiPaths.AttachmentsDirectory(settings.DataRoot, sourceSessionId);
            if (!Directory.Exists(sourceDirectory))
            {
                return;
            }

            var targetDirectory = MochiPaths.AttachmentsDirectory(settings.DataRoot, targetSessionId);
            foreach (var attachmentId in messages.SelectMany(message => message.Blocks).Where(block => block.Kind == BlockKind.Attachment && !string.IsNullOrEmpty(block.AttachmentId)).Select(block => block.AttachmentId!).Distinct())
            {
                foreach (var file in Directory.EnumerateFiles(sourceDirectory, attachmentId + ".*"))
                {
                    Directory.CreateDirectory(targetDirectory);
                    File.Copy(file, Path.Combine(targetDirectory, Path.GetFileName(file)), overwrite: true);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Fork still succeeds even if attachment files could not be copied; message history retains the labels.
        }
    }

    public async Task RegenerateFromUserMessageAsync(string sessionId, int userMessageSeq, AgentMode mode, string? profileId = null, CancellationToken cancellationToken = default)
    {
        string text;
        List<MessageReference> references;
        List<AttachmentInput> attachments;
        string resolvedProfileId;
        var gate = await AcquireEditGateAsync(sessionId, cancellationToken);
        try
        {
            var session = sessions.GetSession(sessionId) ?? throw new InvalidOperationException("会话不存在");
            resolvedProfileId = ResolveProfile(session, profileId).Id;

            var message = sessions.GetMessages(sessionId).FirstOrDefault(item => item.Seq == userMessageSeq && item.Role == MessageRole.User)
                ?? throw new InvalidOperationException("找不到要重新生成的用户消息");
            text = string.Join("\n", message.Blocks.Where(block => block.Kind == BlockKind.Text).Select(block => block.Text));
            references = message.Blocks
                .Where(block => block.Kind == BlockKind.Reference && !string.IsNullOrEmpty(block.RefKind) && !string.IsNullOrEmpty(block.RefId))
                .Select(block => new MessageReference(block.RefKind!, block.RefId!, block.Text ?? block.RefId!))
                .ToList();
            attachments = new List<AttachmentInput>();
            var attachmentDirectory = MochiPaths.AttachmentsDirectory(settings.DataRoot, sessionId);
            foreach (var block in message.Blocks.Where(block => block.Kind == BlockKind.Attachment && !string.IsNullOrEmpty(block.AttachmentId)))
            {
                var stored = Directory.Exists(attachmentDirectory)
                    ? Directory.EnumerateFiles(attachmentDirectory, block.AttachmentId + ".*").FirstOrDefault()
                    : null;
                if (stored is null)
                {
                    continue;
                }

                attachments.Add(new AttachmentInput(block.AttachmentId!, block.FileName ?? Path.GetFileName(stored), block.MediaType ?? "application/octet-stream", stored));
            }

            sessions.DeleteMessagesFromSeq(sessionId, userMessageSeq);
            sessions.DeleteTurnsFrom(sessionId, userMessageSeq);
            sessions.RestoreLatestCompletedSnapshot(sessionId);
            session.UpdatedAt = SessionStore.NowMs();
            sessions.UpdateSession(session);
            Publish(new SessionResetEvent(sessionId));
            Publish(new SessionChangedEvent(session));
        }
        finally
        {
            gate.Release();
        }

        await RunTurnAsync(sessionId, mode, text, resolvedProfileId, references, attachments, cancellationToken);
    }

    private async Task<(AIAgent Agent, AgentSession Session)> BuildAgentAsync(SessionRecord session, AgentMode mode, ProviderProfile profile, string profileId, CancellationToken cancellationToken)
    {
        var workspace = session.WorkspaceId is null ? null : workspaces.Get(session.WorkspaceId);
        var workingRoot = workspace?.RootPath ?? settings.GetDefaultWorkingDirectory();
        var searchConfig = settings.GetSearchConfig();
        var webSearch = mode == AgentMode.Work && searchConfig.Enabled ? new WebSearchService(searchConfig) : null;
        var skillDirectories = new List<string>();
        var appSkills = MochiPaths.SkillsDirectory(settings.DataRoot);
        if (Directory.Exists(appSkills))
        {
            skillDirectories.Add(appSkills);
        }

        foreach (var extra in settings.Get("extraSkillDirectories", new List<string>()))
        {
            if (!string.IsNullOrWhiteSpace(extra) && Directory.Exists(extra))
            {
                skillDirectories.Add(extra);
            }
        }

        if (!string.IsNullOrWhiteSpace(workspace?.RootPath))
        {
            foreach (var relative in new[] { ".agents/skills", "skills" })
            {
                var directory = Path.Combine(workspace.RootPath, relative);
                if (Directory.Exists(directory))
                {
                    skillDirectories.Add(directory);
                }
            }
        }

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
            TodoProvider = _todoProvider,
            ModeProvider = _modeProvider,
            WebSearch = webSearch,
            McpTools = mode == AgentMode.Work ? (mcp?.Tools ?? []) : [],
            McpAutoAllowTools = mode == AgentMode.Work ? mcp?.AutoAllowTools : null,
            Templates = mode == AgentMode.Work ? (templates?.List() ?? []) : [],
            SkillDirectories = skillDirectories,
            RequestCard = (title, questionsJson, cancellationToken) => RequestCardAsync(session.Id, title, questionsJson, cancellationToken),
        };
        var agent = agentBuilder(context);
        var snapshot = sessions.GetSnapshot(session.Id);
        AgentSession agentSession;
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
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                agentSession = await agent.CreateSessionAsync(cancellationToken);
            }
        }

        return (agent, agentSession);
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
                await PersistApprovalPauseAsync(state);
            }
            else
            {
                await CompleteTurnAsync(state);
            }
        }
        finally
        {
            _currentAssistants.TryRemove(state.Session.Id, out _);
        }
    }

    private async Task<string> RequestCardAsync(string sessionId, string title, string questionsJson, CancellationToken cancellationToken)
    {
        if (!_currentAssistants.TryGetValue(sessionId, out var assistant))
        {
            throw new InvalidOperationException("当前没有进行中的回合，无法显示卡片");
        }

        var requestId = NewId();
        var block = new MessageBlock
        {
            Kind = BlockKind.Card,
            RequestId = requestId,
            Text = title,
            CardJson = questionsJson,
            Decision = "pending",
            Status = "pending",
        };
        var pending = new PendingCard(sessionId, assistant, block);
        _pendingCards[requestId] = pending;
        assistant.Blocks.Add(block);
        sessions.UpdateMessage(assistant);
        Publish(new MessageUpsertedEvent(assistant));
        using var registration = cancellationToken.Register(() => pending.Completion.TrySetCanceled(cancellationToken));
        try
        {
            return await pending.Completion.Task.ConfigureAwait(false);
        }
        finally
        {
            _pendingCards.TryRemove(requestId, out _);
        }
    }

    public Task AnswerCardAsync(string sessionId, string requestId, string answerJson, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(requestId) || !_pendingCards.TryGetValue(requestId, out var pending))
        {
            throw new InvalidOperationException("卡片不存在或已经处理");
        }

        if (pending.SessionId != sessionId)
        {
            throw new InvalidOperationException("卡片不属于当前会话");
        }

        if (string.IsNullOrWhiteSpace(answerJson))
        {
            throw new ArgumentException("卡片答案不能为空", nameof(answerJson));
        }

        pending.Block.Decision = "answered";
        pending.Block.Result = answerJson;
        pending.Block.Status = "done";
        sessions.UpdateMessage(pending.Assistant);
        Publish(new MessageUpsertedEvent(pending.Assistant));
        if (!pending.Completion.TrySetResult(answerJson))
        {
            throw new InvalidOperationException("卡片已经处理");
        }

        return Task.CompletedTask;
    }

    private void ProcessUpdate(TurnState state, AgentResponseUpdate update)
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
                    Emit(state, force: true);
                    break;
                case FunctionResultContent result:
                    AddToolResult(state, result);
                    Emit(state, force: true);
                    break;
                case ToolApprovalRequestContent request:
                    AddApprovalRequest(state, request);
                    Emit(state, force: true);
                    break;
                case ErrorContent error:
                    state.Assistant.Blocks.Add(new MessageBlock { Kind = BlockKind.Error, ErrorMessage = error.Message });
                    Emit(state, force: true);
                    break;
            }
        }

        if (state.TextDirty && (DateTime.UtcNow - state.LastEmitUtc).TotalMilliseconds >= 50)
        {
            Emit(state, force: false);
        }
    }

    private async Task PersistApprovalPauseAsync(TurnState state)
    {
        var snapshot = await state.Agent.SerializeSessionAsync(state.AgentSession);
        sessions.SaveSnapshot(state.Session.Id, snapshot.GetRawText());
        state.Assistant.Status = MessageStatus.WaitingApproval;
        sessions.UpdateMessage(state.Assistant);
        state.Session.UpdatedAt = SessionStore.NowMs();
        sessions.UpdateSession(state.Session);

        foreach (var request in state.PendingApprovals)
        {
            var call = request.ToolCall as FunctionCallContent;
            var args = call is null ? "{}" : JsonSerializer.Serialize(call.Arguments ?? new Dictionary<string, object?>(), JsonDefaults.Options);
            approvals.AddPending(
                state.Session.Id,
                state.Assistant.Id,
                request.RequestId,
                call?.Name ?? "",
                args,
                JsonSerializer.Serialize(request, AIJsonUtilities.DefaultOptions),
                state.Mode);
        }

        Emit(state, force: true);
    }

    private async Task CompleteTurnAsync(TurnState state)
    {
        var snapshot = await state.Agent.SerializeSessionAsync(state.AgentSession);
        var json = snapshot.GetRawText();
        state.Assistant.Status = MessageStatus.Complete;
        sessions.UpdateMessage(state.Assistant);
        sessions.SaveSnapshot(state.Session.Id, json);
        sessions.SaveTurn(state.Session.Id, state.UserMessageSeq, json);
        state.Session.UpdatedAt = SessionStore.NowMs();
        sessions.UpdateSession(state.Session);
        Emit(state, force: true);
        Publish(new SessionChangedEvent(state.Session));
        await PublishHarnessStateAsync(state.Session.Id, state.Mode, state.AgentSession);
    }

    private void RollBackTurn(TurnState state, Exception? exception, bool canceled)
    {
        approvals.CancelPendingForSession(state.Session.Id);
        ExpirePendingCards(state.Assistant);
        if (exception is not null)
        {
            state.Assistant.Blocks.Add(new MessageBlock { Kind = BlockKind.Error, ErrorMessage = exception.Message });
        }

        state.Assistant.Status = canceled ? MessageStatus.Interrupted : MessageStatus.Failed;
        sessions.UpdateMessage(state.Assistant);
        sessions.RestoreLatestCompletedSnapshot(state.Session.Id);
        Emit(state, force: true);
    }

    private void FailTurn(MessageRecord assistant, SessionRecord session, Exception exception)
    {
        approvals.CancelPendingForSession(session.Id);
        ExpirePendingCards(assistant);
        assistant.Blocks.Add(new MessageBlock { Kind = BlockKind.Error, ErrorMessage = exception.Message });
        assistant.Status = MessageStatus.Failed;
        sessions.UpdateMessage(assistant);
        sessions.RestoreLatestCompletedSnapshot(session.Id);
        Publish(new MessageUpsertedEvent(assistant));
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
        var args = JsonSerializer.Serialize(call.Arguments ?? new Dictionary<string, object?>(), JsonDefaults.Options);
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
        var args = call is null ? "{}" : JsonSerializer.Serialize(call.Arguments ?? new Dictionary<string, object?>(), JsonDefaults.Options);
        if (!state.Assistant.Blocks.Any(item => item.Kind == BlockKind.ApprovalRequest && item.RequestId == request.RequestId))
        {
            state.Assistant.Blocks.Add(new MessageBlock
            {
                Kind = BlockKind.ApprovalRequest,
                RequestId = request.RequestId,
                CallId = call?.CallId,
                ToolName = call?.Name,
                ArgsJson = args,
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
        Publish(new MessageUpsertedEvent(state.Assistant));
    }

    private void Publish(SessionEvent sessionEvent) => events.Publish(sessionEvent);

    public async Task<HarnessState> GetHarnessStateAsync(string sessionId, AgentMode mode, CancellationToken cancellationToken = default)
    {
        if (mode != AgentMode.Work)
        {
            return new HarnessState("", []);
        }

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

        try
        {
            var (_, agentSession) = await BuildAgentAsync(session, mode, profile, profileId, cancellationToken);
            return await ReadHarnessStateAsync(agentSession, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new HarnessState("plan", []);
        }
    }

    private async Task<HarnessState> ReadHarnessStateAsync(AgentSession agentSession, CancellationToken cancellationToken)
    {
        var mode = await _modeProvider.GetModeAsync(agentSession, cancellationToken);
        var todos = await _todoProvider.GetAllTodosAsync(agentSession, cancellationToken) ?? [];
        return new HarnessState(string.IsNullOrWhiteSpace(mode) ? "plan" : mode, todos);
    }

    private async Task PublishHarnessStateAsync(string sessionId, AgentMode mode, AgentSession agentSession)
    {
        if (mode != AgentMode.Work)
        {
            return;
        }

        try
        {
            var state = await ReadHarnessStateAsync(agentSession, CancellationToken.None);
            Publish(new HarnessStateChangedEvent(sessionId, state.Mode, state.Todos));
        }
        catch (Exception)
        {
            // Harness state is advisory; never break an active turn because it could not be read.
        }
    }

    private static void ExpirePendingCards(MessageRecord assistant)
    {
        foreach (var block in assistant.Blocks.Where(item => item.Kind == BlockKind.Card && item.Decision == "pending"))
        {
            block.Decision = "expired";
            block.Status = "done";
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
                if (!string.IsNullOrEmpty(candidate))
                {
                    settings.AddWhitelistDirectory(candidate!);
                }
            }
        }
        catch (Exception)
        {
            // Whitelisting is best-effort; the tool policy override still applies.
        }
    }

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

    private static List<MessageBlock> BuildUserBlocks(string text, IReadOnlyList<MessageReference> references, IReadOnlyList<AttachmentInput> attachments)
    {
        var blocks = new List<MessageBlock> { new() { Kind = BlockKind.Text, Text = text } };
        foreach (var reference in references)
        {
            blocks.Add(new MessageBlock { Kind = BlockKind.Reference, RefKind = reference.Kind, RefId = reference.Id, Text = reference.Title });
        }

        foreach (var attachment in attachments)
        {
            blocks.Add(new MessageBlock { Kind = BlockKind.Attachment, AttachmentId = attachment.Id, FileName = attachment.FileName, MediaType = attachment.MediaType });
        }

        return blocks;
    }

    private ChatMessage BuildUserChatMessage(string text, IReadOnlyList<MessageReference> references, IReadOnlyList<AttachmentInput> attachments, string workingRoot)
    {
        var builder = new StringBuilder();
        foreach (var reference in references)
        {
            builder.AppendLine(ResolveReference(reference, workingRoot));
            builder.AppendLine();
        }

        var extraContents = new List<AIContent>();
        foreach (var attachment in attachments)
        {
            if (attachment.MediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var bytes = File.ReadAllBytes(attachment.StoredPath);
                    extraContents.Add(new DataContent(bytes, attachment.MediaType) { Name = attachment.FileName });
                    builder.AppendLine($"[图片附件：{attachment.FileName}]").AppendLine();
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    builder.AppendLine($"[图片附件 {attachment.FileName} 无法读取：{exception.Message}]").AppendLine();
                }
            }
            else if (attachment.MediaType.StartsWith("text/", StringComparison.OrdinalIgnoreCase) || attachment.MediaType is "application/json")
            {
                try
                {
                    var content = File.ReadAllText(attachment.StoredPath);
                    builder.AppendLine($"【附件 {attachment.FileName}】").AppendLine(Truncate(content, 20000)).AppendLine();
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    builder.AppendLine($"[附件 {attachment.FileName} 无法读取：{exception.Message}]").AppendLine();
                }
            }
            else
            {
                builder.AppendLine($"[文件附件：{attachment.FileName}，保存路径 {attachment.StoredPath}]").AppendLine();
            }
        }

        var contents = new List<AIContent> { new TextContent((builder.Length > 0 ? builder + "【用户问题】\n" : "") + text) };
        contents.AddRange(extraContents);
        return new ChatMessage(ChatRole.User, contents);
    }

    private string ResolveReference(MessageReference reference, string workingRoot)
    {
        switch (reference.Kind)
        {
            case "note":
                var note = data.GetNote(reference.Id);
                return note is null ? $"[引用笔记 {reference.Title} 已不存在]" : $"【引用笔记：{note.Title}（id={note.Id}，标签={note.Tags}）】\n{Truncate(note.ContentMd, 4000)}";
            case "fragment":
                var fragment = data.GetFragment(reference.Id);
                return fragment is null ? $"[引用碎片 {reference.Title} 已不存在]" : $"【引用碎片：{fragment.Id}（标签={fragment.Tags}）】\n{Truncate(fragment.Text, 2000)}";
            case "todo":
                var todo = data.GetTodo(reference.Id);
                return todo is null ? $"[引用待办 {reference.Title} 已不存在]" : $"【引用待办：{todo.Title}（状态={todo.Status}，备注={todo.Notes}）】";
            case "session":
                var session = sessions.GetSession(reference.Id);
                if (session is null)
                {
                    return $"[引用会话 {reference.Title} 已不存在]";
                }

                var messages = sessions.GetMessages(session.Id);
                var lines = new List<string>();
                var used = 0;
                foreach (var message in messages.Skip(Math.Max(0, messages.Count - 8)))
                {
                    var messageText = string.Join("\n", message.Blocks.Where(block => block.Kind == BlockKind.Text).Select(block => block.Text));
                    if (string.IsNullOrWhiteSpace(messageText))
                    {
                        continue;
                    }

                    var line = $"{(message.Role == MessageRole.User ? "用户" : "助手")}：{Truncate(messageText, 600)}";
                    if (used + line.Length > 3000)
                    {
                        break;
                    }

                    used += line.Length;
                    lines.Add(line);
                }

                return $"【引用会话：{session.Title}】\n" + string.Join("\n", lines);
            case "file":
                try
                {
                    var root = Path.GetFullPath(workingRoot);
                    var full = Path.GetFullPath(Path.Combine(root, reference.Id));
                    if (!PathPolicy.IsWithin(full, root))
                    {
                        return "[引用文件位于工作区之外，已忽略]";
                    }

                    if (!File.Exists(full))
                    {
                        return $"[引用文件 {reference.Title} 已不存在]";
                    }

                    var info = new FileInfo(full);
                    if (info.Length > 200_000)
                    {
                        return $"[引用文件 {reference.Title} 较大（{info.Length} 字节），请用 read_file 分段读取]";
                    }

                    return $"【引用文件：{reference.Title}】\n{Truncate(File.ReadAllText(full), 4000)}";
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    return $"[引用文件读取失败：{exception.Message}]";
                }
            default:
                return $"[引用 {reference.Kind}:{reference.Title}]";
        }
    }

    private static string Truncate(string? text, int maxLength)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }

        return text.Length <= maxLength ? text : text[..maxLength] + "…";
    }

    private static string NewId() => Guid.NewGuid().ToString("N");

    private static string MakeTitle(string text)
    {
        var firstLine = text.Trim().Split('\n', 2)[0].Trim();
        if (firstLine.Length == 0)
        {
            return DefaultTitle;
        }

        return firstLine.Length <= 24 ? firstLine : firstLine[..24] + "…";
    }

    private sealed class PendingCard(string sessionId, MessageRecord assistant, MessageBlock block)
    {
        public string SessionId { get; } = sessionId;
        public MessageRecord Assistant { get; } = assistant;
        public MessageBlock Block { get; } = block;
        public TaskCompletionSource<string> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class TurnState(        SessionRecord session,
        MessageRecord assistant,
        AIAgent agent,
        AgentSession agentSession,
        int userMessageSeq,
        AgentMode mode,
        string profileId)
    {
        public SessionRecord Session { get; } = session;
        public MessageRecord Assistant { get; } = assistant;
        public AIAgent Agent { get; } = agent;
        public AgentSession AgentSession { get; } = agentSession;
        public int UserMessageSeq { get; } = userMessageSeq;
        public AgentMode Mode { get; } = mode;
        public string ProfileId { get; } = profileId;
        public List<ToolApprovalRequestContent> PendingApprovals { get; } = [];
        public DateTime LastEmitUtc { get; set; } = DateTime.MinValue;
        public bool TextDirty { get; set; }
    }
}