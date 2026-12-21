using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Mochi.Core.Domain;
using Mochi.Core.Storage;
using Mochi.Core.Tools;

namespace Mochi.Core.Sessions;

public sealed partial class SessionEngine
{
    private readonly SessionRuntimeContext _ctx;
    private readonly SessionTurnRunner _runner;

    public SessionEngine(SessionEngineDependencies deps)
    {
        _ctx = new SessionRuntimeContext(deps);
        _runner = new SessionTurnRunner(_ctx, RequestCardAsync, ExpirePendingCards);
    }

    public void ForgetConversation(string conversationId) => _ctx.ForgetConversation(conversationId);

    public Conversation UpdateToolGroups(string conversationId, IReadOnlyCollection<string> groups)
    {
        var current = _ctx.Conversations.Get(conversationId) ?? throw new InvalidOperationException("对话不存在。");
        var normalized = groups
            .Where(g => !string.IsNullOrWhiteSpace(g))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g, StringComparer.Ordinal)
            .ToList();
        var updated = current with { EnabledToolGroups = normalized, UpdatedAt = SqliteUtil.NowMs() };
        _ctx.Conversations.Update(updated);
        _ctx.Publish(new ConversationChangedEvent(updated));
        return updated;
    }

    public IReadOnlyList<AuditEntry> ListAuditEntries(string conversationId)
    {
        var entries = new List<AuditEntry>();
        foreach (var approval in _ctx.Approvals.ListByConversation(conversationId))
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

        foreach (var msg in _ctx.Conversations.GetMessages(conversationId))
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
        using var lease = await _ctx.AcquireEditGateAsync(conversationId, cancellationToken);
        var conv = _ctx.Conversations.Get(conversationId) ?? throw new InvalidOperationException("对话不存在。");
        var resolved = _ctx.ResolveProvider(conv, providerId);
        await _runner.RunTurnCoreAsync(conv, text, resolved.Profile, resolved.ApiKey, references ?? [], attachments ?? [], cancellationToken);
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
        using var lease = await _ctx.AcquireRunGateAsync(conversationId, cancellationToken);
        _ctx.RegisterActive(conversationId, linked);
        string? assistantId = null;
        try
        {
            var approval = _ctx.Approvals.GetByRequestId(conversationId, requestId);
            if (approval is null || approval.Decision is not null)
            {
                throw new InvalidOperationException("审批请求不存在或已处理。");
            }

            if (approval.ConversationId != conversationId)
            {
                throw new InvalidOperationException("审批请求不属于当前对话。");
            }

            var conv = _ctx.Conversations.Get(conversationId) ?? throw new InvalidOperationException("对话不存在。");
            var assistant = _ctx.Conversations.GetMessages(conversationId).FirstOrDefault(m => m.Id == approval.MessageId)
                            ?? throw new InvalidOperationException("待审批的消息不存在。");
            assistantId = assistant.Id;
            var effectiveScope = decision == ApprovalDecision.Denied && scope == ApprovalScope.Session
                ? ApprovalScope.Once
                : scope;

            var pendingForMessage = _ctx.Approvals.ListPending(conversationId)
                .Where(a => a.MessageId == approval.MessageId)
                .ToList();
            var hasOtherPending = pendingForMessage.Any(a => a.Id != approval.Id);

            // 校验审批数据完整性后再变更状态。
            _ = BuildApprovalResponse(approval, decision, effectiveScope, reason);

            if (hasOtherPending)
            {
                ApplyApprovalPolicy(conv, approval, decision, effectiveScope);
                _ctx.Approvals.RecordDecision(approval.Id, decision, effectiveScope, reason);
                _ctx.Publish(new AuditChangedEvent(conversationId));
                UpdateApprovalBlock(assistant, requestId, decision, effectiveScope, reason, MessageStatus.WaitingApproval);
                return;
            }

            var resolved = _ctx.ResolveProvider(conv, null);
            var disposables = new List<IDisposable>();
            SessionTurnRunner.BuiltAgent built;
            try
            {
                built = await _runner.BuildAgentAsync(conv, resolved.Profile, resolved.ApiKey, disposables, linked.Token);
            }
            catch (OperationCanceledException)
            {
                _ctx.DisposeAll(disposables);
                _ctx.Approvals.ExpireDecisions(pendingForMessage.Select(p => p.Id), "用户取消");
                _runner.FailOrInterruptMessage(assistant, null, canceled: true);
                _ctx.Publish(new AuditChangedEvent(conversationId));
                return;
            }
            catch (Exception ex)
            {
                _ctx.DisposeAll(disposables);
                _ctx.Approvals.ExpireDecisions(pendingForMessage.Select(p => p.Id), "恢复会话失败");
                _runner.FailOrInterruptMessage(assistant, ex, canceled: false);
                _ctx.Publish(new AuditChangedEvent(conversationId));
                return;
            }

            try
            {
                // 先确认 Agent 构建成功，再持久化 Always/Session 授权规则。
                ApplyApprovalPolicy(conv, approval, decision, effectiveScope);
                _ctx.Approvals.RecordDecision(approval.Id, decision, effectiveScope, reason);
                _ctx.Publish(new AuditChangedEvent(conversationId));

                assistant = UpdateApprovalBlock(assistant, requestId, decision, effectiveScope, reason, MessageStatus.Streaming);

                var responseContents = _ctx.Approvals.ListByConversation(conversationId)
                    .Where(a => a.MessageId == assistant.Id)
                    .OrderBy(a => a.CreatedAt)
                    .Select(entry =>
                    {
                        if (entry.Id == approval.Id)
                        {
                            return BuildApprovalResponse(entry, decision, effectiveScope, reason);
                        }

                        var entryDecision = string.Equals(entry.Decision, "approved", StringComparison.OrdinalIgnoreCase)
                            ? ApprovalDecision.Approved
                            : ApprovalDecision.Denied;
                        var entryScope = entry.Scope?.ToLowerInvariant() switch
                        {
                            "always" => ApprovalScope.Always,
                            "session" => ApprovalScope.Session,
                            _ => ApprovalScope.Once,
                        };
                        return BuildApprovalResponse(entry, entryDecision, entryScope, entry.Reason);
                    })
                    .ToList();

                await _runner.RunBuiltTurnAsync(conv, assistant, built, assistant.Seq - 1, new ChatMessage(ChatRole.User, responseContents), linked.Token);
            }
            finally
            {
                _ctx.DisposeAll(disposables);
            }
        }
        finally
        {
            _ctx.UnregisterActive(conversationId, linked);
            if (assistantId is not null)
            {
                _ctx.MessageLocks.TryRemove(assistantId, out _);
            }
        }
    }

    private void ApplyApprovalPolicy(Conversation conv, ApprovalEntry approval, ApprovalDecision decision, ApprovalScope effectiveScope)
    {
        if (decision == ApprovalDecision.Approved)
        {
            if (effectiveScope == ApprovalScope.Always)
            {
                _ctx.ToolPolicies.SetOverride(approval.ToolName, ToolPolicy.Allow);
                _ctx.TryWhitelistReadApproval(conv, approval);
            }
            else if (effectiveScope == ApprovalScope.Session)
            {
                var allowSet = _ctx.SessionAllow.GetOrAdd(conv.Id, _ => new HashSet<string>(StringComparer.Ordinal));
                lock (allowSet)
                {
                    allowSet.Add(approval.ToolName);
                }
            }
        }
        else if (effectiveScope == ApprovalScope.Always)
        {
            _ctx.ToolPolicies.SetOverride(approval.ToolName, ToolPolicy.Deny);
        }
    }

    private MessageEntry UpdateApprovalBlock(
        MessageEntry assistant,
        string requestId,
        ApprovalDecision decision,
        ApprovalScope effectiveScope,
        string? reason,
        MessageStatus status)
    {
        lock (_ctx.GetMessageLock(assistant.Id))
        {
            foreach (var block in assistant.Blocks.Where(b => b.Kind == BlockKind.ApprovalRequest && b.RequestId == requestId))
            {
                block.Decision = decision.ToString().ToLowerInvariant();
                block.Scope = effectiveScope.ToString().ToLowerInvariant();
                block.Reason = reason;
                block.Status = "done";
            }

            assistant = assistant with { Status = status };
            _ctx.Conversations.UpdateMessage(assistant);
            _ctx.PublishMessage(assistant);
            return assistant;
        }
    }

    private static AIContent BuildApprovalResponse(ApprovalEntry approval, ApprovalDecision decision, ApprovalScope scope, string? reason)
    {
        var request = JsonSerializer.Deserialize<ToolApprovalRequestContent>(approval.RequestJson, AIJsonUtilities.DefaultOptions)
                      ?? throw new InvalidOperationException("审批请求数据损坏。");
        return (decision, scope) switch
        {
            (ApprovalDecision.Approved, ApprovalScope.Session or ApprovalScope.Always) => request.CreateAlwaysApproveToolResponse(reason),
            _ => request.CreateResponse(decision == ApprovalDecision.Approved, reason),
        };
    }

    public async Task CancelTurnAsync(string conversationId)
    {
        if (_ctx.TryCancelActive(conversationId))
        {
            return;
        }

        using var lease = await _ctx.TryAcquireGateAsync(conversationId);
        if (lease is null)
        {
            return;
        }

        var pendingApprovals = _ctx.Approvals.ListPending(conversationId);
        if (pendingApprovals.Count == 0)
        {
            return;
        }

        _ctx.Approvals.ExpireDecisions(pendingApprovals.Select(p => p.Id), "用户取消");

        var messageIds = pendingApprovals.Select(p => p.MessageId).Distinct(StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
        foreach (var msg in _ctx.Conversations.GetMessages(conversationId).Where(m => messageIds.Contains(m.Id)))
        {
            lock (_ctx.GetMessageLock(msg.Id))
            {
                foreach (var block in msg.Blocks.Where(b => b.Kind is BlockKind.ApprovalRequest or BlockKind.Card && b.Decision == "pending"))
                {
                    block.Decision = "expired";
                    block.Status = "done";
                }

                var updatedMsg = msg with { Status = MessageStatus.Interrupted };
                _ctx.Conversations.UpdateMessage(updatedMsg);
                _ctx.PublishMessage(updatedMsg);
            }
        }

        var conv = _ctx.Conversations.Get(conversationId);
        if (conv is not null)
        {
            var latest = _ctx.Conversations.GetLatestSnapshotBefore(conversationId, int.MaxValue);
            _ctx.Conversations.Update(conv with { SnapshotJson = latest, UpdatedAt = SqliteUtil.NowMs() });
        }

        _ctx.Publish(new AuditChangedEvent(conversationId));
    }
}
