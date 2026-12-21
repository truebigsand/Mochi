using Microsoft.Extensions.Logging;
using Mochi.Core.Domain;
using Mochi.Core.Storage;

namespace Mochi.Core.Sessions;

public sealed partial class SessionEngine
{
    public async Task<string> UndoToBeforeUserMessageAsync(string conversationId, int userMessageSeq, CancellationToken cancellationToken = default)
    {
        using var lease = await _ctx.AcquireEditGateAsync(conversationId, cancellationToken);
        var conv = _ctx.Conversations.Get(conversationId) ?? throw new InvalidOperationException("对话不存在。");
        var messages = _ctx.Conversations.GetMessages(conversationId);
        var target = messages.FirstOrDefault(item => item.Seq == userMessageSeq && item.Role == MessageRole.User)
                     ?? throw new InvalidOperationException("找不到要撤销的用户消息。");

        var text = string.Join("\n", target.Blocks.Where(block => block.Kind == BlockKind.Text).Select(block => block.Text));
        var restoredSnapshot = _ctx.Conversations.GetLatestSnapshotBefore(conversationId, userMessageSeq);
        _ctx.Conversations.TruncateFromSeq(conversationId, userMessageSeq, restoredSnapshot);

        var remaining = messages.Where(item => item.Seq < userMessageSeq).ToList();
        CleanupRemovedAttachments(conversationId, remaining);

        var updated = conv with { SnapshotJson = restoredSnapshot, UpdatedAt = SqliteUtil.NowMs() };
        _ctx.Publish(new ConversationResetEvent(conversationId));
        _ctx.Publish(new ConversationChangedEvent(updated));
        return text;
    }

    public async Task<Conversation> ForkFromUserMessageAsync(string conversationId, int userMessageSeq, CancellationToken cancellationToken = default)
    {
        using var lease = await _ctx.AcquireEditGateAsync(conversationId, cancellationToken);
        var source = _ctx.Conversations.Get(conversationId) ?? throw new InvalidOperationException("对话不存在。");
        var messages = _ctx.Conversations.GetMessages(conversationId);
        var target = messages.FirstOrDefault(item => item.Seq == userMessageSeq && item.Role == MessageRole.User)
                     ?? throw new InvalidOperationException("找不到要分叉的用户消息。");

        var includedMessages = messages.Where(item => item.Seq <= userMessageSeq || IsAssistantReplyOf(item, userMessageSeq, messages)).ToList();
        var maxIncludedSeq = includedMessages.Count == 0 ? target.Seq : includedMessages.Max(m => m.Seq);
        var includedTurns = _ctx.Conversations.GetTurnsUpTo(conversationId, userMessageSeq);
        var lastSnapshot = includedTurns.Count > 0 ? includedTurns[^1].SnapshotJson : null;

        var forkId = SessionRuntimeContext.NewId();
        var copiedPaths = CopyAttachmentFiles(source.Id, forkId, includedMessages.Where(m => m.Seq <= maxIncludedSeq).ToList());
        Conversation fork;
        try
        {
            fork = _ctx.Conversations.CreateFork(
                source,
                $"{source.Title}（分叉）",
                includedMessages,
                includedTurns,
                lastSnapshot,
                msg => PrepareForkBlocks(SessionRuntimeContext.CloneBlocks(msg.Blocks), copiedPaths),
                forkId);
        }
        catch
        {
            _ctx.AttachmentStore.DeleteConversationDirectory(forkId);
            throw;
        }

        _ctx.Publish(new ConversationChangedEvent(fork));
        return fork;
    }

    public async Task RegenerateFromUserMessageAsync(
        string conversationId,
        int userMessageSeq,
        string? providerId = null,
        CancellationToken cancellationToken = default)
    {
        using var lease = await _ctx.AcquireEditGateAsync(conversationId, cancellationToken);
        var conv = _ctx.Conversations.Get(conversationId) ?? throw new InvalidOperationException("对话不存在。");
        var resolved = _ctx.ResolveProvider(conv, providerId);
        var messages = _ctx.Conversations.GetMessages(conversationId);
        var target = messages.FirstOrDefault(item => item.Seq == userMessageSeq && item.Role == MessageRole.User)
                     ?? throw new InvalidOperationException("找不到要重新生成的用户消息。");

        var text = string.Join("\n", target.Blocks.Where(block => block.Kind == BlockKind.Text).Select(block => block.Text));
        var references = target.Blocks
            .Where(block => block.Kind == BlockKind.Reference && !string.IsNullOrEmpty(block.RefKind) && !string.IsNullOrEmpty(block.RefId))
            .Select(block => new MessageReference(block.RefKind!, block.RefId!, block.Text ?? block.RefId!))
            .ToList();
        var attachments = FindAttachments(conversationId, target.Blocks);

        var restoredSnapshot = _ctx.Conversations.GetLatestSnapshotBefore(conversationId, userMessageSeq);
        _ctx.Conversations.TruncateFromSeq(conversationId, userMessageSeq, restoredSnapshot);

        var updated = conv with { SnapshotJson = restoredSnapshot, UpdatedAt = SqliteUtil.NowMs() };
        _ctx.Publish(new ConversationResetEvent(conversationId));
        _ctx.Publish(new ConversationChangedEvent(updated));

        await _runner.RunTurnCoreAsync(updated, text, resolved.Profile, resolved.ApiKey, references, attachments, cancellationToken);
    }

    private static List<MessageBlock> PrepareForkBlocks(List<MessageBlock> blocks, Dictionary<string, string> copiedPaths)
    {
        foreach (var block in blocks)
        {
            if (block.Kind == BlockKind.Attachment && !string.IsNullOrEmpty(block.AttachmentId))
            {
                block.StoredPath = copiedPaths.TryGetValue(block.AttachmentId!, out var targetPath) ? targetPath : null;
            }
            else if (block.Kind is BlockKind.ApprovalRequest or BlockKind.Card && block.Decision == "pending")
            {
                block.Decision = "expired";
                block.Status = "done";
            }
        }

        return blocks;
    }

    private static bool IsAssistantReplyOf(MessageEntry candidate, int userSeq, List<MessageEntry> all)
    {
        if (candidate.Role != MessageRole.Assistant || candidate.Seq <= userSeq)
        {
            return false;
        }

        var nextUser = all.FirstOrDefault(m => m.Role == MessageRole.User && m.Seq > userSeq);
        return nextUser is null || candidate.Seq < nextUser.Seq;
    }

    private List<AttachmentInput> FindAttachments(string conversationId, IReadOnlyList<MessageBlock> blocks)
    {
        var result = new List<AttachmentInput>();
        var directory = AppPaths.ConversationAttachmentsDirectory(_ctx.DataRoot, conversationId);
        foreach (var block in blocks.Where(b => b.Kind == BlockKind.Attachment && !string.IsNullOrEmpty(b.AttachmentId)))
        {
            var stored = block.StoredPath;
            if (string.IsNullOrWhiteSpace(stored) || !File.Exists(stored))
            {
                stored = Directory.Exists(directory)
                    ? Directory.EnumerateFiles(directory, block.AttachmentId + ".*").FirstOrDefault()
                    : null;
            }

            if (stored is null || !File.Exists(stored))
            {
                continue;
            }

            result.Add(new AttachmentInput(
                block.AttachmentId!,
                block.FileName ?? Path.GetFileName(stored),
                block.MediaType ?? "application/octet-stream",
                stored));
        }

        return result;
    }

    private Dictionary<string, string> CopyAttachmentFiles(string sourceConversationId, string targetConversationId, IReadOnlyList<MessageEntry> messages)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var sourceDir = AppPaths.ConversationAttachmentsDirectory(_ctx.DataRoot, sourceConversationId);
            if (!Directory.Exists(sourceDir))
            {
                return map;
            }

            var targetDir = AppPaths.ConversationAttachmentsDirectory(_ctx.DataRoot, targetConversationId);
            foreach (var attachmentId in CollectAttachmentIds(messages))
            {
                foreach (var file in Directory.EnumerateFiles(sourceDir, attachmentId + ".*"))
                {
                    Directory.CreateDirectory(targetDir);
                    var dest = Path.Combine(targetDir, Path.GetFileName(file));
                    File.Copy(file, dest, overwrite: true);
                    map[attachmentId] = dest;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _ctx.Logger?.LogWarning(ex, "分叉对话复制附件失败：{Source} -> {Target}", sourceConversationId, targetConversationId);
        }

        return map;
    }

    private void CleanupRemovedAttachments(string conversationId, IEnumerable<MessageEntry> remainingMessages)
        => _ctx.AttachmentStore.DeleteUnusedFiles(conversationId, CollectAttachmentIds(remainingMessages));

    private static IEnumerable<string> CollectAttachmentIds(IEnumerable<MessageEntry> messages)
        => messages
            .SelectMany(message => message.Blocks)
            .Where(block => block.Kind == BlockKind.Attachment && !string.IsNullOrEmpty(block.AttachmentId))
            .Select(block => block.AttachmentId!)
            .Distinct(StringComparer.OrdinalIgnoreCase);
}
