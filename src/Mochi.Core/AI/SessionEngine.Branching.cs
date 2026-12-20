using Mochi.Core.Domain;
using Mochi.Core.Storage;

namespace Mochi.Core.AI;

public sealed partial class SessionEngine
{
    public async Task<string> UndoToBeforeUserMessageAsync(string conversationId, int userMessageSeq, CancellationToken cancellationToken = default)
    {
        var gate = await AcquireEditGateAsync(conversationId, cancellationToken);
        try
        {
            var conv = conversations.Get(conversationId) ?? throw new InvalidOperationException("对话不存在。");
            var messages = conversations.GetMessages(conversationId);
            var target = messages.FirstOrDefault(item => item.Seq == userMessageSeq && item.Role == MessageRole.User)
                         ?? throw new InvalidOperationException("找不到要撤销的用户消息。");

            var text = string.Join("\n", target.Blocks.Where(block => block.Kind == BlockKind.Text).Select(block => block.Text));
            var restoredSnapshot = conversations.GetLatestSnapshotBefore(conversationId, userMessageSeq);
            conversations.TruncateFromSeq(conversationId, userMessageSeq, restoredSnapshot);

            var remaining = messages.Where(item => item.Seq < userMessageSeq).ToList();
            CleanupRemovedAttachments(conversationId, remaining);

            var updated = conv with { SnapshotJson = restoredSnapshot, UpdatedAt = SqliteUtil.NowMs() };
            conversations.Update(updated);
            Publish(new ConversationResetEvent(conversationId));
            Publish(new ConversationChangedEvent(updated));
            return text;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<Conversation> ForkFromUserMessageAsync(string conversationId, int userMessageSeq, CancellationToken cancellationToken = default)
    {
        var gate = await AcquireEditGateAsync(conversationId, cancellationToken);
        try
        {
            var source = conversations.Get(conversationId) ?? throw new InvalidOperationException("对话不存在。");
            var messages = conversations.GetMessages(conversationId);
            var target = messages.FirstOrDefault(item => item.Seq == userMessageSeq && item.Role == MessageRole.User)
                         ?? throw new InvalidOperationException("找不到要分叉的用户消息。");

            var includedMessages = messages.Where(item => item.Seq <= userMessageSeq || IsAssistantReplyOf(item, userMessageSeq, messages)).ToList();
            var maxIncludedSeq = includedMessages.Count == 0 ? target.Seq : includedMessages.Max(m => m.Seq);
            var includedTurns = conversations.GetTurnsUpTo(conversationId, userMessageSeq);
            var lastSnapshot = includedTurns.Count > 0 ? includedTurns[^1].SnapshotJson : null;

            var fork = conversations.Create(
                $"{source.Title}（分叉）",
                source.Mode,
                ConversationOrigin.Main,
                source.WorkspaceId,
                source.ProviderId,
                source.EnabledToolGroups);

            foreach (var msg in includedMessages)
            {
                conversations.AppendMessage(fork.Id, msg.Role, msg.Status, CloneBlocks(msg.Blocks), msg.ProviderId);
            }

            foreach (var turn in includedTurns)
            {
                conversations.SaveTurn(fork.Id, turn.UserSeq, turn.SnapshotJson);
            }

            var updatedFork = fork with { SnapshotJson = lastSnapshot, UpdatedAt = SqliteUtil.NowMs() };
            conversations.Update(updatedFork);
            CopyAttachmentFiles(source.Id, fork.Id, includedMessages.Where(m => m.Seq <= maxIncludedSeq).ToList());
            Publish(new ConversationChangedEvent(updatedFork));
            return updatedFork;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task RegenerateFromUserMessageAsync(
        string conversationId,
        int userMessageSeq,
        string? providerId = null,
        CancellationToken cancellationToken = default)
    {
        var gate = await AcquireEditGateAsync(conversationId, cancellationToken);
        try
        {
            var conv = conversations.Get(conversationId) ?? throw new InvalidOperationException("对话不存在。");
            var resolved = ResolveProvider(conv, providerId);
            var messages = conversations.GetMessages(conversationId);
            var target = messages.FirstOrDefault(item => item.Seq == userMessageSeq && item.Role == MessageRole.User)
                         ?? throw new InvalidOperationException("找不到要重新生成的用户消息。");

            var text = string.Join("\n", target.Blocks.Where(block => block.Kind == BlockKind.Text).Select(block => block.Text));
            var references = target.Blocks
                .Where(block => block.Kind == BlockKind.Reference && !string.IsNullOrEmpty(block.RefKind) && !string.IsNullOrEmpty(block.RefId))
                .Select(block => new MessageReference(block.RefKind!, block.RefId!, block.Text ?? block.RefId!))
                .ToList();
            var attachments = FindAttachments(conversationId, target.Blocks);

            var restoredSnapshot = conversations.GetLatestSnapshotBefore(conversationId, userMessageSeq);
            conversations.TruncateFromSeq(conversationId, userMessageSeq, restoredSnapshot);

            var updated = conv with { SnapshotJson = restoredSnapshot, UpdatedAt = SqliteUtil.NowMs() };
            conversations.Update(updated);
            Publish(new ConversationResetEvent(conversationId));
            Publish(new ConversationChangedEvent(updated));

            await RunTurnCoreAsync(updated, text, resolved.Profile, resolved.ApiKey, references, attachments, cancellationToken);
        }
        finally
        {
            gate.Release();
        }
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
        var directory = AppPaths.ConversationAttachmentsDirectory(dataRoot, conversationId);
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

    private void CopyAttachmentFiles(string sourceConversationId, string targetConversationId, IReadOnlyList<MessageEntry> messages)
    {
        try
        {
            var sourceDir = AppPaths.ConversationAttachmentsDirectory(dataRoot, sourceConversationId);
            if (!Directory.Exists(sourceDir))
            {
                return;
            }

            var targetDir = AppPaths.ConversationAttachmentsDirectory(dataRoot, targetConversationId);
            foreach (var attachmentId in CollectAttachmentIds(messages))
            {
                foreach (var file in Directory.EnumerateFiles(sourceDir, attachmentId + ".*"))
                {
                    Directory.CreateDirectory(targetDir);
                    File.Copy(file, Path.Combine(targetDir, Path.GetFileName(file)), overwrite: true);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private void CleanupRemovedAttachments(string conversationId, IEnumerable<MessageEntry> remainingMessages)
        => attachmentStore.DeleteUnusedFiles(conversationId, CollectAttachmentIds(remainingMessages));

    private static IEnumerable<string> CollectAttachmentIds(IEnumerable<MessageEntry> messages)
        => messages
            .SelectMany(message => message.Blocks)
            .Where(block => block.Kind == BlockKind.Attachment && !string.IsNullOrEmpty(block.AttachmentId))
            .Select(block => block.AttachmentId!)
            .Distinct(StringComparer.OrdinalIgnoreCase);
}
