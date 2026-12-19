using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Mochi.Core.Data;
using Mochi.Core.Tools;

namespace Mochi.Core.Agent;

public sealed class ChatRunner(
    SessionStore sessions,
    ApprovalStore approvals,
    SettingsService settings,
    ProviderStore providers,
    WorkspaceStore workspaces,
    ToolPolicyService toolPolicies,
    Func<AgentBuildContext, AIAgent> agentBuilder,
    SessionEventBus events)
{
    private const string DefaultTitle = "新对话";
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new();
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _active = new();

    public async Task RunTurnAsync(string sessionId, AgentMode mode, string text, string? profileId = null, CancellationToken cancellationToken = default)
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
            profileId ??= session.LastModelProfileId ?? settings.GetDefaultModelProfileId();
            if (string.IsNullOrEmpty(profileId))
            {
                throw new InvalidOperationException("尚未配置模型，请先在设置中添加模型配置");
            }

            var profile = providers.Get(profileId) ?? throw new InvalidOperationException("模型配置不存在");
            var now = SessionStore.NowMs();
            var userSeq = sessions.GetNextSeq(sessionId);
            var userMessage = new MessageRecord
            {
                Id = NewId(),
                SessionId = sessionId,
                Seq = userSeq,
                Role = MessageRole.User,
                Blocks = [new MessageBlock { Kind = BlockKind.Text, Text = text }],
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
                ModelProfileId = profileId,
            };
            sessions.InsertMessage(assistant);
            Publish(new MessageUpsertedEvent(assistant));

            session.LastModelProfileId = profileId;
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
                (agent, agentSession) = await BuildAgentAsync(session, mode, profile, profileId, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                FailTurn(assistant, session, ex);
                return;
            }

            var state = new TurnState(session, assistant, agent, agentSession, userSeq, mode, profileId);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _active[sessionId] = linked;
            try
            {
                await DriveAsync(state, new ChatMessage(ChatRole.User, text), linked.Token);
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
            var profileId = session.LastModelProfileId ?? settings.GetDefaultModelProfileId() ?? throw new InvalidOperationException("尚未配置模型");
            var profile = providers.Get(profileId) ?? throw new InvalidOperationException("模型配置不存在");
            var effectiveScope = decision == ApprovalDecision.Denied && scope == ApprovalScope.Session ? ApprovalScope.Once : scope;
            var request = JsonSerializer.Deserialize<ToolApprovalRequestContent>(approval.RequestJson, AIJsonUtilities.DefaultOptions)
                ?? throw new InvalidOperationException("审批请求数据损坏");

            if (decision == ApprovalDecision.Approved && effectiveScope == ApprovalScope.Always)
            {
                toolPolicies.SetOverride(approval.ToolName, ToolPolicyKind.Allow);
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

    private async Task<(AIAgent Agent, AgentSession Session)> BuildAgentAsync(SessionRecord session, AgentMode mode, ProviderProfile profile, string profileId, CancellationToken cancellationToken)
    {
        var workspace = session.WorkspaceId is null ? null : workspaces.Get(session.WorkspaceId);
        var context = new AgentBuildContext
        {
            SessionId = session.Id,
            Mode = mode,
            Profile = profile,
            ApiKey = providers.GetApiKey(profileId),
            WorkingRoot = workspace?.RootPath ?? settings.GetDefaultWorkingDirectory(),
            DataRoot = settings.DataRoot,
            ToolPolicies = toolPolicies,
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
    }

    private void RollBackTurn(TurnState state, Exception? exception, bool canceled)
    {
        approvals.CancelPendingForSession(state.Session.Id);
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

    private sealed class TurnState(
        SessionRecord session,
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