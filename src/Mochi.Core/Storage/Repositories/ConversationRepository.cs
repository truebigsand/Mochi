using System.Text.Json;
using Microsoft.Data.Sqlite;
using Mochi.Core.Domain;

namespace Mochi.Core.Storage.Repositories;

public sealed class ConversationRepository(Database db, AttachmentStore attachments)
{
    public Conversation Create(
        string title,
        AppMode mode,
        ConversationOrigin origin = ConversationOrigin.Main,
        string? workspaceId = null,
        string? providerId = null,
        IReadOnlyList<string>? enabledToolGroups = null)
    {
        var now = SqliteUtil.NowMs();
        var conv = new Conversation(
            Guid.NewGuid().ToString("N"),
            string.IsNullOrWhiteSpace(title) ? "新对话" : title.Trim(),
            mode,
            origin,
            workspaceId,
            providerId,
            Pinned: false,
            SnapshotJson: null,
            EnabledToolGroups: enabledToolGroups,
            now,
            now);

        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO conversations (id, title, mode, origin, workspace_id, provider_id, pinned, snapshot_json, enabled_tool_groups_json, created_at, updated_at)
            VALUES ($id, $title, $mode, $origin, $ws, $prov, 0, NULL, $tools, $created, $updated)
            """;
        command.Parameters.AddWithValue("$id", conv.Id);
        command.Parameters.AddWithValue("$title", conv.Title);
        command.Parameters.AddWithValue("$mode", conv.Mode.ToString());
        command.Parameters.AddWithValue("$origin", conv.Origin.ToString());
        command.Parameters.AddWithValue("$ws", (object?)conv.WorkspaceId ?? DBNull.Value);
        command.Parameters.AddWithValue("$prov", (object?)conv.ProviderId ?? DBNull.Value);
        command.Parameters.AddWithValue("$tools", conv.EnabledToolGroups is null ? DBNull.Value : JsonSerializer.Serialize(conv.EnabledToolGroups, JsonDefaults.Options));
        command.Parameters.AddWithValue("$created", conv.CreatedAt);
        command.Parameters.AddWithValue("$updated", conv.UpdatedAt);
        command.ExecuteNonQuery();
        return conv;
    }

    public Conversation? Get(string id)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, title, mode, origin, workspace_id, provider_id, pinned, snapshot_json, enabled_tool_groups_json, created_at, updated_at
            FROM conversations WHERE id = $id
            """;
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? MapConversation(reader) : null;
    }

    public List<Conversation> List(AppMode? mode = null, string? workspaceId = null, bool includeAllWorkspaces = true)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        var conditions = new List<string>();
        if (mode is not null)
        {
            conditions.Add("mode = $mode");
            command.Parameters.AddWithValue("$mode", mode.Value.ToString());
        }

        if (!includeAllWorkspaces)
        {
            if (workspaceId is null)
            {
                conditions.Add("workspace_id IS NULL");
            }
            else
            {
                conditions.Add("workspace_id = $ws");
                command.Parameters.AddWithValue("$ws", workspaceId);
            }
        }

        var where = conditions.Count == 0 ? "" : "WHERE " + string.Join(" AND ", conditions);
        command.CommandText = $"""
            SELECT id, title, mode, origin, workspace_id, provider_id, pinned, snapshot_json, enabled_tool_groups_json, created_at, updated_at
            FROM conversations {where}
            ORDER BY pinned DESC, updated_at DESC
            """;
        using var reader = command.ExecuteReader();
        var list = new List<Conversation>();
        while (reader.Read())
        {
            list.Add(MapConversation(reader));
        }

        return list;
    }

    public List<Conversation> Search(string query, int limit = 100)
    {
        var trimmed = query.Trim();
        if (trimmed.Length == 0)
        {
            return List();
        }

        var candidates = List();
        var list = new List<Conversation>();
        using var connection = db.Open();
        foreach (var conv in candidates)
        {
            if (list.Count >= limit)
            {
                break;
            }

            if (conv.Title.Contains(trimmed, StringComparison.OrdinalIgnoreCase))
            {
                list.Add(conv);
                continue;
            }

            if (ConversationMessagesContainText(connection, conv.Id, trimmed))
            {
                list.Add(conv);
            }
        }

        return list;
    }

    private static bool ConversationMessagesContainText(SqliteConnection connection, string conversationId, string query)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT blocks_json FROM messages WHERE conversation_id = $cid ORDER BY seq ASC";
        command.Parameters.AddWithValue("$cid", conversationId);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            List<MessageBlock> blocks;
            try
            {
                blocks = JsonSerializer.Deserialize<List<MessageBlock>>(reader.GetString(0), JsonDefaults.Options) ?? [];
            }
            catch (JsonException)
            {
                continue;
            }

            foreach (var block in blocks)
            {
                var candidate = block.Kind switch
                {
                    BlockKind.Text => block.Text,
                    BlockKind.Reference => block.Text,
                    BlockKind.Attachment => block.FileName,
                    BlockKind.Card => block.Text,
                    BlockKind.Error => block.ErrorMessage,
                    _ => null,
                };
                if (!string.IsNullOrEmpty(candidate) && candidate.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            var joinedText = string.Join("\n", blocks.Where(b => b.Kind == BlockKind.Text && !string.IsNullOrEmpty(b.Text)).Select(b => b.Text));
            if (joinedText.Length > 0 && joinedText.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public void UpdateTitleAndProvider(string id, string title, string? providerId, long updatedAt)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE conversations SET title = $title, provider_id = $prov, updated_at = $updated WHERE id = $id";
        command.Parameters.AddWithValue("$title", title.Trim());
        command.Parameters.AddWithValue("$prov", (object?)providerId ?? DBNull.Value);
        command.Parameters.AddWithValue("$updated", updatedAt);
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    public void Update(Conversation conv)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE conversations
            SET title = $title, mode = $mode, workspace_id = $ws, provider_id = $prov,
                pinned = $pinned, snapshot_json = $snap, enabled_tool_groups_json = $tools, updated_at = $updated
            WHERE id = $id
            """;
        command.Parameters.AddWithValue("$title", conv.Title.Trim());
        command.Parameters.AddWithValue("$mode", conv.Mode.ToString());
        command.Parameters.AddWithValue("$ws", (object?)conv.WorkspaceId ?? DBNull.Value);
        command.Parameters.AddWithValue("$prov", (object?)conv.ProviderId ?? DBNull.Value);
        command.Parameters.AddWithValue("$pinned", conv.Pinned ? 1 : 0);
        command.Parameters.AddWithValue("$snap", (object?)conv.SnapshotJson ?? DBNull.Value);
        command.Parameters.AddWithValue("$tools", conv.EnabledToolGroups is null ? DBNull.Value : JsonSerializer.Serialize(conv.EnabledToolGroups, JsonDefaults.Options));
        command.Parameters.AddWithValue("$updated", conv.UpdatedAt);
        command.Parameters.AddWithValue("$id", conv.Id);
        command.ExecuteNonQuery();
    }

    public void Delete(string id, bool deleteAttachments = true)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM conversations WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
        if (deleteAttachments)
        {
            attachments.DeleteConversationDirectory(id);
        }
    }

    public MessageEntry AppendMessage(string conversationId, MessageRole role, MessageStatus status, List<MessageBlock> blocks, string? providerId = null)
    {
        var now = SqliteUtil.NowMs();
        using var connection = db.Open();
        using var transaction = connection.BeginTransaction();
        var seq = NextSeq(connection, transaction, conversationId);
        var message = new MessageEntry(Guid.NewGuid().ToString("N"), conversationId, seq, role, status, blocks, providerId, now);
        InsertMessage(connection, transaction, message);
        TouchConversation(connection, transaction, conversationId, now);
        transaction.Commit();
        return message;
    }

    public void UpdateMessage(MessageEntry message)
    {
        using var connection = db.Open();
        using var transaction = connection.BeginTransaction();
        UpdateMessageCore(connection, transaction, message);
        TouchConversation(connection, transaction, message.ConversationId, SqliteUtil.NowMs());
        transaction.Commit();
    }

    public List<MessageEntry> GetMessages(string conversationId)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, conversation_id, seq, role, status, blocks_json, provider_id, created_at
            FROM messages WHERE conversation_id = $cid ORDER BY seq ASC
            """;
        command.Parameters.AddWithValue("$cid", conversationId);
        using var reader = command.ExecuteReader();
        var list = new List<MessageEntry>();
        while (reader.Read())
        {
            list.Add(MapMessage(reader));
        }

        return list;
    }

    public int CountAllMessages()
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM messages";
        return Convert.ToInt32(command.ExecuteScalar());
    }

    public void CompleteTurn(MessageEntry assistantMessage, int userSeq, string snapshotJson)
    {
        var now = SqliteUtil.NowMs();
        using var connection = db.Open();
        using var transaction = connection.BeginTransaction();
        UpdateMessageCore(connection, transaction, assistantMessage);
        UpsertTurn(connection, transaction, assistantMessage.ConversationId, userSeq, snapshotJson, now);
        UpdateSnapshot(connection, transaction, assistantMessage.ConversationId, snapshotJson, now);
        transaction.Commit();
    }

    public void PauseTurnForApproval(
        MessageEntry assistantMessage,
        string snapshotJson,
        IEnumerable<ApprovalEntry> pendingApprovals,
        ApprovalRepository approvals)
    {
        var now = SqliteUtil.NowMs();
        using var connection = db.Open();
        using var transaction = connection.BeginTransaction();
        UpdateMessageCore(connection, transaction, assistantMessage);
        UpdateSnapshot(connection, transaction, assistantMessage.ConversationId, snapshotJson, now);
        foreach (var approval in pendingApprovals)
        {
            approvals.AddPending(connection, transaction, approval);
        }

        transaction.Commit();
    }

    public void SaveTurn(string conversationId, int userSeq, string snapshotJson)
    {
        var now = SqliteUtil.NowMs();
        using var connection = db.Open();
        using var transaction = connection.BeginTransaction();
        UpsertTurn(connection, transaction, conversationId, userSeq, snapshotJson, now);
        UpdateSnapshot(connection, transaction, conversationId, snapshotJson, now);
        transaction.Commit();
    }

    public string? GetLatestSnapshotBefore(string conversationId, int beforeUserSeq)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT snapshot_json FROM turns
            WHERE conversation_id = $cid AND user_seq < $seq
            ORDER BY user_seq DESC LIMIT 1
            """;
        command.Parameters.AddWithValue("$cid", conversationId);
        command.Parameters.AddWithValue("$seq", beforeUserSeq);
        return command.ExecuteScalar() as string;
    }

    public List<TurnSnapshot> GetTurnsUpTo(string conversationId, int maxUserSeq)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, conversation_id, user_seq, snapshot_json, completed_at
            FROM turns WHERE conversation_id = $cid AND user_seq <= $seq
            ORDER BY user_seq ASC
            """;
        command.Parameters.AddWithValue("$cid", conversationId);
        command.Parameters.AddWithValue("$seq", maxUserSeq);
        using var reader = command.ExecuteReader();
        var list = new List<TurnSnapshot>();
        while (reader.Read())
        {
            list.Add(new TurnSnapshot(reader.GetString(0), reader.GetString(1), reader.GetInt32(2), reader.GetString(3), reader.GetInt64(4)));
        }

        return list;
    }

    public void TruncateFromSeq(string conversationId, int fromSeq, string? restoredSnapshotJson)
    {
        var now = SqliteUtil.NowMs();
        using var connection = db.Open();
        using var transaction = connection.BeginTransaction();
        foreach (var (sql, paramName) in new[]
                 {
                     ("DELETE FROM approvals WHERE conversation_id = $cid AND message_id IN (SELECT id FROM messages WHERE conversation_id = $cid AND seq >= $seq)", "$seq"),
                     ("DELETE FROM messages WHERE conversation_id = $cid AND seq >= $seq", "$seq"),
                     ("DELETE FROM turns WHERE conversation_id = $cid AND user_seq >= $seq", "$seq"),
                 })
        {
            using var cmd = connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = sql;
            cmd.Parameters.AddWithValue("$cid", conversationId);
            cmd.Parameters.AddWithValue(paramName, fromSeq);
            cmd.ExecuteNonQuery();
        }

        UpdateSnapshot(connection, transaction, conversationId, restoredSnapshotJson, now);
        transaction.Commit();
    }

    public Conversation CreateFork(
        Conversation source,
        string forkTitle,
        IReadOnlyList<MessageEntry> includedMessages,
        IReadOnlyList<TurnSnapshot> includedTurns,
        string? snapshotJson,
        Func<MessageEntry, List<MessageBlock>> cloneBlocks,
        string? forcedId = null)
    {
        var now = SqliteUtil.NowMs();
        var forkId = forcedId ?? Guid.NewGuid().ToString("N");
        var toolGroupsJson = source.EnabledToolGroups is null
            ? null
            : JsonSerializer.Serialize(source.EnabledToolGroups, JsonDefaults.Options);
        var fork = new Conversation(
            forkId,
            forkTitle,
            source.Mode,
            ConversationOrigin.Main,
            source.WorkspaceId,
            source.ProviderId,
            Pinned: false,
            snapshotJson,
            source.EnabledToolGroups,
            now,
            now);

        SqliteExecutor.InTransaction(db, (connection, transaction) =>
        {
            using (var insertConv = connection.CreateCommand())
            {
                insertConv.Transaction = transaction;
                insertConv.CommandText = """
                    INSERT INTO conversations (id, title, mode, origin, workspace_id, provider_id, pinned, snapshot_json, enabled_tool_groups_json, created_at, updated_at)
                    VALUES ($id, $title, $mode, $origin, $ws, $prov, 0, $snap, $groups, $created, $updated)
                    """;
                insertConv.Parameters.AddWithValue("$id", fork.Id);
                insertConv.Parameters.AddWithValue("$title", fork.Title);
                insertConv.Parameters.AddWithValue("$mode", fork.Mode.ToString());
                insertConv.Parameters.AddWithValue("$origin", fork.Origin.ToString());
                insertConv.Parameters.AddWithValue("$ws", (object?)fork.WorkspaceId ?? DBNull.Value);
                insertConv.Parameters.AddWithValue("$prov", (object?)fork.ProviderId ?? DBNull.Value);
                insertConv.Parameters.AddWithValue("$snap", (object?)fork.SnapshotJson ?? DBNull.Value);
                insertConv.Parameters.AddWithValue("$groups", (object?)toolGroupsJson ?? DBNull.Value);
                insertConv.Parameters.AddWithValue("$created", fork.CreatedAt);
                insertConv.Parameters.AddWithValue("$updated", fork.UpdatedAt);
                insertConv.ExecuteNonQuery();
            }

            var seqMap = new Dictionary<int, int>();
            var nextSeq = 1;
            foreach (var msg in includedMessages)
            {
                seqMap[msg.Seq] = nextSeq;
                var newMsg = new MessageEntry(
                    Guid.NewGuid().ToString("N"),
                    fork.Id,
                    nextSeq,
                    msg.Role,
                    msg.Status,
                    cloneBlocks(msg),
                    msg.ProviderId,
                    msg.CreatedAt);
                InsertMessage(connection, transaction, newMsg);
                nextSeq++;
            }

            foreach (var turn in includedTurns)
            {
                if (seqMap.TryGetValue(turn.UserSeq, out var mappedSeq))
                {
                    UpsertTurn(connection, transaction, fork.Id, mappedSeq, turn.SnapshotJson, turn.CompletedAt);
                }
            }
        });

        return fork;
    }

    public int RecoverStreamingMessages()
    {
        using var connection = db.Open();
        using var transaction = connection.BeginTransaction();
        var affected = new List<MessageEntry>();
        using (var select = connection.CreateCommand())
        {
            select.Transaction = transaction;
            select.CommandText = """
                SELECT id, conversation_id, seq, role, status, blocks_json, provider_id, created_at
                FROM messages WHERE status = 'Streaming'
                """;
            using var reader = select.ExecuteReader();
            while (reader.Read())
            {
                affected.Add(MapMessage(reader));
            }
        }

        var now = SqliteUtil.NowMs();
        foreach (var message in affected)
        {
            foreach (var block in message.Blocks)
            {
                if (block.Kind is BlockKind.Card or BlockKind.ApprovalRequest && block.Decision == "pending")
                {
                    block.Decision = "expired";
                    block.Status = "done";
                }

                if (block.Kind == BlockKind.ToolCall && block.Status == "running")
                {
                    block.Status = "interrupted";
                }
            }

            UpdateMessageCore(connection, transaction, message with { Status = MessageStatus.Interrupted });
            using var expireApprovals = connection.CreateCommand();
            expireApprovals.Transaction = transaction;
            expireApprovals.CommandText = "UPDATE approvals SET decision = 'expired', scope = 'once', reason = '应用重启后已过期', decided_at = $now WHERE message_id = $mid AND decision IS NULL";
            expireApprovals.Parameters.AddWithValue("$now", now);
            expireApprovals.Parameters.AddWithValue("$mid", message.Id);
            expireApprovals.ExecuteNonQuery();
        }

        transaction.Commit();
        return affected.Count;
    }

    private static int NextSeq(SqliteConnection connection, SqliteTransaction transaction, string conversationId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT COALESCE(MAX(seq), 0) + 1 FROM messages WHERE conversation_id = $cid";
        command.Parameters.AddWithValue("$cid", conversationId);
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private static void InsertMessage(SqliteConnection connection, SqliteTransaction transaction, MessageEntry msg)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO messages (id, conversation_id, seq, role, status, blocks_json, provider_id, created_at)
            VALUES ($id, $cid, $seq, $role, $status, $blocks, $prov, $created)
            """;
        command.Parameters.AddWithValue("$id", msg.Id);
        command.Parameters.AddWithValue("$cid", msg.ConversationId);
        command.Parameters.AddWithValue("$seq", msg.Seq);
        command.Parameters.AddWithValue("$role", msg.Role.ToString());
        command.Parameters.AddWithValue("$status", msg.Status.ToString());
        command.Parameters.AddWithValue("$blocks", JsonSerializer.Serialize(msg.Blocks, JsonDefaults.Options));
        command.Parameters.AddWithValue("$prov", (object?)msg.ProviderId ?? DBNull.Value);
        command.Parameters.AddWithValue("$created", msg.CreatedAt);
        command.ExecuteNonQuery();
    }

    private static void UpdateMessageCore(SqliteConnection connection, SqliteTransaction transaction, MessageEntry msg)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE messages SET status = $status, blocks_json = $blocks, provider_id = $prov WHERE id = $id
            """;
        command.Parameters.AddWithValue("$status", msg.Status.ToString());
        command.Parameters.AddWithValue("$blocks", JsonSerializer.Serialize(msg.Blocks, JsonDefaults.Options));
        command.Parameters.AddWithValue("$prov", (object?)msg.ProviderId ?? DBNull.Value);
        command.Parameters.AddWithValue("$id", msg.Id);
        command.ExecuteNonQuery();
    }

    private static void UpsertTurn(SqliteConnection connection, SqliteTransaction transaction, string cid, int userSeq, string snapshotJson, long now)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO turns (id, conversation_id, user_seq, snapshot_json, completed_at)
            VALUES ($id, $cid, $seq, $snap, $now)
            ON CONFLICT(conversation_id, user_seq) DO UPDATE SET snapshot_json = excluded.snapshot_json, completed_at = excluded.completed_at
            """;
        command.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("N"));
        command.Parameters.AddWithValue("$cid", cid);
        command.Parameters.AddWithValue("$seq", userSeq);
        command.Parameters.AddWithValue("$snap", snapshotJson);
        command.Parameters.AddWithValue("$now", now);
        command.ExecuteNonQuery();
    }

    private static void UpdateSnapshot(SqliteConnection connection, SqliteTransaction transaction, string cid, string? snapshotJson, long now)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE conversations SET snapshot_json = $snap, updated_at = $now WHERE id = $cid";
        command.Parameters.AddWithValue("$snap", (object?)snapshotJson ?? DBNull.Value);
        command.Parameters.AddWithValue("$now", now);
        command.Parameters.AddWithValue("$cid", cid);
        command.ExecuteNonQuery();
    }

    private static void TouchConversation(SqliteConnection connection, SqliteTransaction transaction, string cid, long now)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE conversations SET updated_at = $now WHERE id = $cid";
        command.Parameters.AddWithValue("$now", now);
        command.Parameters.AddWithValue("$cid", cid);
        command.ExecuteNonQuery();
    }

    private static Conversation MapConversation(SqliteDataReader reader)
    {
        IReadOnlyList<string>? toolGroups = null;
        if (!reader.IsDBNull(8))
        {
            try
            {
                toolGroups = JsonSerializer.Deserialize<List<string>>(reader.GetString(8), JsonDefaults.Options);
            }
            catch (JsonException)
            {
                // 避免损坏的工具组 JSON 意外恢复全部默认工具组，降级为空集合。
                toolGroups = [];
            }
        }

        return new Conversation(
            reader.GetString(0),
            reader.GetString(1),
            SqliteUtil.ParseEnum(reader.GetString(2), AppMode.Daily),
            SqliteUtil.ParseEnum(reader.GetString(3), ConversationOrigin.Main),
            reader.IsDBNull(4) ? null : reader.GetString(4),
            reader.IsDBNull(5) ? null : reader.GetString(5),
            reader.GetInt64(6) != 0,
            reader.IsDBNull(7) ? null : reader.GetString(7),
            toolGroups,
            reader.GetInt64(9),
            reader.GetInt64(10));
    }

    private static MessageEntry MapMessage(SqliteDataReader reader)
    {
        List<MessageBlock> blocks;
        try
        {
            blocks = JsonSerializer.Deserialize<List<MessageBlock>>(reader.GetString(5), JsonDefaults.Options) ?? [];
        }
        catch (JsonException)
        {
            blocks = [new MessageBlock { Kind = BlockKind.Error, ErrorMessage = "消息内容解析失败。" }];
        }

        return new MessageEntry(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetInt32(2),
            SqliteUtil.ParseEnum(reader.GetString(3), MessageRole.Assistant),
            SqliteUtil.ParseEnum(reader.GetString(4), MessageStatus.Complete),
            blocks,
            reader.IsDBNull(6) ? null : reader.GetString(6),
            reader.GetInt64(7));
    }
}
