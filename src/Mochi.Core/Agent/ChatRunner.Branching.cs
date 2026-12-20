using System.Text.Json;
using Mochi.Core.Data;

namespace Mochi.Core.Agent;

public sealed partial class ChatRunner
{
    public async Task<string> UndoToBeforeUserMessageAsync(string sessionId, int userMessageSeq, CancellationToken cancellationToken = default)
    {
        var gate = await AcquireEditGateAsync(sessionId, cancellationToken);
        try
        {
            var session = sessions.GetSession(sessionId) ?? throw new InvalidOperationException("会话不存在");
            var messages = sessions.GetMessages(sessionId);
            var message = messages.FirstOrDefault(item => item.Seq == userMessageSeq && item.Role == MessageRole.User)
                ?? throw new InvalidOperationException("找不到要撤销的用户消息");
            var text = string.Join("\n", message.Blocks.Where(block => block.Kind == BlockKind.Text).Select(block => block.Text));
            sessions.TruncateFromSeq(sessionId, userMessageSeq);
            CleanupRemovedAttachments(sessionId, messages.Where(item => item.Seq < userMessageSeq));
            session.UpdatedAt = SqliteUtil.NowMs();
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
                var clone = CloneMessage(message);
                clone.Id = NewId();
                clone.SessionId = fork.Id;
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

    public async Task RegenerateFromUserMessageAsync(string sessionId, int userMessageSeq, AgentMode mode, string? profileId = null, CancellationToken cancellationToken = default)
    {
        var gate = await AcquireEditGateAsync(sessionId, cancellationToken);
        try
        {
            var session = sessions.GetSession(sessionId) ?? throw new InvalidOperationException("会话不存在");
            var resolvedProfile = ResolveProfile(session, profileId);

            var messages = sessions.GetMessages(sessionId);
            var message = messages.FirstOrDefault(item => item.Seq == userMessageSeq && item.Role == MessageRole.User)
                ?? throw new InvalidOperationException("找不到要重新生成的用户消息");
            var text = string.Join("\n", message.Blocks.Where(block => block.Kind == BlockKind.Text).Select(block => block.Text));
            var references = message.Blocks
                .Where(block => block.Kind == BlockKind.Reference && !string.IsNullOrEmpty(block.RefKind) && !string.IsNullOrEmpty(block.RefId))
                .Select(block => new MessageReference(block.RefKind!, block.RefId!, block.Text ?? block.RefId!))
                .ToList();
            var attachments = FindAttachments(sessionId, message.Blocks);

            sessions.TruncateFromSeq(sessionId, userMessageSeq);
            session.UpdatedAt = SqliteUtil.NowMs();
            sessions.UpdateSession(session);
            Publish(new SessionResetEvent(sessionId));
            Publish(new SessionChangedEvent(session));

            // 保持同一把会话锁，避免截断与重新生成之间被并发请求抢锁。
            await RunTurnCoreAsync(session, mode, text, resolvedProfile.Id, resolvedProfile.Profile, references, attachments, cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    private List<AttachmentInput> FindAttachments(string sessionId, IReadOnlyList<MessageBlock> blocks)
    {
        var attachments = new List<AttachmentInput>();
        var attachmentDirectory = MochiPaths.AttachmentsDirectory(settings.DataRoot, sessionId);
        foreach (var block in blocks.Where(block => block.Kind == BlockKind.Attachment && !string.IsNullOrEmpty(block.AttachmentId)))
        {
            var stored = Directory.Exists(attachmentDirectory)
                ? Directory.EnumerateFiles(attachmentDirectory, block.AttachmentId + ".*").FirstOrDefault()
                : null;
            if (stored is null)
            {
                continue;
            }

            attachments.Add(new AttachmentInput(
                block.AttachmentId!,
                block.FileName ?? Path.GetFileName(stored),
                block.MediaType ?? "application/octet-stream",
                stored));
        }

        return attachments;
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
            foreach (var attachmentId in CollectAttachmentIds(messages))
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
            // 分叉不因附件复制失败而中断；历史消息保留附件标签。
        }
    }

    private void CleanupRemovedAttachments(string sessionId, IEnumerable<MessageRecord> remainingMessages)
    {
        new AttachmentStore(settings.DataRoot).DeleteUnusedFiles(sessionId, CollectAttachmentIds(remainingMessages));
    }

    private static IEnumerable<string> CollectAttachmentIds(IEnumerable<MessageRecord> messages)
        => messages
            .SelectMany(message => message.Blocks)
            .Where(block => block.Kind == BlockKind.Attachment && !string.IsNullOrEmpty(block.AttachmentId))
            .Select(block => block.AttachmentId!)
            .Distinct(StringComparer.OrdinalIgnoreCase);
}
