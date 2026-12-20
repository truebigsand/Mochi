using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Mochi.Core.Data;

public sealed class SessionStore(MochiDb db)
{
    public static long NowMs() => SqliteUtil.NowMs();

    public SessionRecord CreateSession(string title, SessionOrigin origin, string? workspaceId = null)
    {
        var now = NowMs();
        var session = new SessionRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            Title = string.IsNullOrWhiteSpace(title) ? "新对话" : title.Trim(),
            Origin = origin,
            WorkspaceId = workspaceId,
            CreatedAt = now,
            UpdatedAt = now,
        };

        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO sessions (Id, Title, Origin, WorkspaceId, CreatedAt, UpdatedAt, LastModelProfileId, Pinned) VALUES ($id, $title, $origin, $workspace, $created, $updated, NULL, 0)";
        command.Parameters.AddWithValue("$id", session.Id);
        command.Parameters.AddWithValue("$title", session.Title);
        command.Parameters.AddWithValue("$origin", session.Origin.ToString());
        command.Parameters.AddWithValue("$workspace", (object?)session.WorkspaceId ?? DBNull.Value);
        command.Parameters.AddWithValue("$created", session.CreatedAt);
        command.Parameters.AddWithValue("$updated", session.UpdatedAt);
        command.ExecuteNonQuery();
        return session;
    }

    public SessionRecord? GetSession(string id)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Title, Origin, WorkspaceId, CreatedAt, UpdatedAt, LastModelProfileId, Pinned FROM sessions WHERE Id = $id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? MapSession(reader) : null;
    }

    public List<SessionRecord> ListSessions()
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Title, Origin, WorkspaceId, CreatedAt, UpdatedAt, LastModelProfileId, Pinned FROM sessions ORDER BY Pinned DESC, UpdatedAt DESC";
        using var reader = command.ExecuteReader();
        var list = new List<SessionRecord>();
        while (reader.Read())
        {
            list.Add(MapSession(reader));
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

    public void UpdateSession(SessionRecord session)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE sessions SET Title = $title, Origin = $origin, WorkspaceId = $workspace, UpdatedAt = $updated, LastModelProfileId = $profile, Pinned = $pinned WHERE Id = $id";
        command.Parameters.AddWithValue("$title", session.Title);
        command.Parameters.AddWithValue("$origin", session.Origin.ToString());
        command.Parameters.AddWithValue("$workspace", (object?)session.WorkspaceId ?? DBNull.Value);
        command.Parameters.AddWithValue("$updated", session.UpdatedAt);
        command.Parameters.AddWithValue("$profile", (object?)session.LastModelProfileId ?? DBNull.Value);
        command.Parameters.AddWithValue("$pinned", session.Pinned ? 1 : 0);
        command.Parameters.AddWithValue("$id", session.Id);
        command.ExecuteNonQuery();
    }

    public void DeleteSession(string sessionId, string? dataRoot = null)
    {
        using var connection = db.Open();
        using var transaction = connection.BeginTransaction();
        foreach (var sql in new[]
                 {
                     "DELETE FROM messages WHERE SessionId = $id",
                     "DELETE FROM turns WHERE SessionId = $id",
                     "DELETE FROM approvals WHERE SessionId = $id",
                     "DELETE FROM sessions WHERE Id = $id",
                 })
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = sql;
            command.Parameters.AddWithValue("$id", sessionId);
            command.ExecuteNonQuery();
        }

        transaction.Commit();

        if (!string.IsNullOrWhiteSpace(dataRoot))
        {
            new AttachmentStore(dataRoot).DeleteSessionDirectory(sessionId);
        }
    }

    public string? GetSnapshot(string sessionId)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT CurrentSnapshotJson FROM sessions WHERE Id = $id";
        command.Parameters.AddWithValue("$id", sessionId);
        var value = command.ExecuteScalar();
        return value is DBNull or null ? null : (string)value;
    }

    public void SaveSnapshot(string sessionId, string? snapshotJson)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE sessions SET CurrentSnapshotJson = $json WHERE Id = $id";
        command.Parameters.AddWithValue("$json", (object?)snapshotJson ?? DBNull.Value);
        command.Parameters.AddWithValue("$id", sessionId);
        command.ExecuteNonQuery();
    }

    public void RestoreLatestCompletedSnapshot(string sessionId)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE sessions SET CurrentSnapshotJson = (SELECT SnapshotJson FROM turns t WHERE t.SessionId = $id ORDER BY t.UserMessageSeq DESC LIMIT 1) WHERE Id = $id";
        command.Parameters.AddWithValue("$id", sessionId);
        command.ExecuteNonQuery();
    }

    public void CompleteTurn(MessageRecord assistant, int userMessageSeq, string? snapshotJson)
    {
        using var connection = db.Open();
        using var transaction = connection.BeginTransaction();
        UpdateMessageCore(connection, transaction, assistant);
        if (snapshotJson is not null)
        {
            using var saveTurn = connection.CreateCommand();
            saveTurn.Transaction = transaction;
            saveTurn.CommandText = "INSERT INTO turns (Id, SessionId, UserMessageSeq, CompletedAt, SnapshotJson) VALUES ($id, $session, $seq, $completed, $snapshot) ON CONFLICT(SessionId, UserMessageSeq) DO UPDATE SET CompletedAt = excluded.CompletedAt, SnapshotJson = excluded.SnapshotJson";
            saveTurn.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("N"));
            saveTurn.Parameters.AddWithValue("$session", assistant.SessionId);
            saveTurn.Parameters.AddWithValue("$seq", userMessageSeq);
            saveTurn.Parameters.AddWithValue("$completed", NowMs());
            saveTurn.Parameters.AddWithValue("$snapshot", snapshotJson);
            saveTurn.ExecuteNonQuery();

            using var saveSnapshot = connection.CreateCommand();
            saveSnapshot.Transaction = transaction;
            saveSnapshot.CommandText = "UPDATE sessions SET CurrentSnapshotJson = $json WHERE Id = $id";
            saveSnapshot.Parameters.AddWithValue("$json", snapshotJson);
            saveSnapshot.Parameters.AddWithValue("$id", assistant.SessionId);
            saveSnapshot.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public void PauseTurnForApproval(MessageRecord assistant, string requestId, string toolName, string argsJson, string requestJson, AgentMode mode, string snapshotJson)
    {
        using var connection = db.Open();
        using var transaction = connection.BeginTransaction();
        UpdateMessageCore(connection, transaction, assistant);
        ApprovalStore.AddPending(connection, transaction, assistant.SessionId, assistant.Id, requestId, toolName, argsJson, requestJson, mode);
        using var saveSnapshot = connection.CreateCommand();
        saveSnapshot.Transaction = transaction;
        saveSnapshot.CommandText = "UPDATE sessions SET CurrentSnapshotJson = $json WHERE Id = $id";
        saveSnapshot.Parameters.AddWithValue("$json", snapshotJson);
        saveSnapshot.Parameters.AddWithValue("$id", assistant.SessionId);
        saveSnapshot.ExecuteNonQuery();
        transaction.Commit();
    }

    public void TruncateFromSeq(string sessionId, int minSeq)
    {
        using var connection = db.Open();
        using var transaction = connection.BeginTransaction();
        using (var delMessages = connection.CreateCommand())
        {
            delMessages.Transaction = transaction;
            delMessages.CommandText = "DELETE FROM messages WHERE SessionId = $id AND Seq >= $seq";
            delMessages.Parameters.AddWithValue("$id", sessionId);
            delMessages.Parameters.AddWithValue("$seq", minSeq);
            delMessages.ExecuteNonQuery();
        }

        using (var delTurns = connection.CreateCommand())
        {
            delTurns.Transaction = transaction;
            delTurns.CommandText = "DELETE FROM turns WHERE SessionId = $id AND UserMessageSeq >= $seq";
            delTurns.Parameters.AddWithValue("$id", sessionId);
            delTurns.Parameters.AddWithValue("$seq", minSeq);
            delTurns.ExecuteNonQuery();
        }

        using (var restore = connection.CreateCommand())
        {
            restore.Transaction = transaction;
            restore.CommandText = "UPDATE sessions SET CurrentSnapshotJson = (SELECT SnapshotJson FROM turns t WHERE t.SessionId = $id ORDER BY t.UserMessageSeq DESC LIMIT 1) WHERE Id = $id";
            restore.Parameters.AddWithValue("$id", sessionId);
            restore.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public void DeleteMessagesFromSeq(string sessionId, int minSeq)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM messages WHERE SessionId = $id AND Seq >= $seq";
        command.Parameters.AddWithValue("$id", sessionId);
        command.Parameters.AddWithValue("$seq", minSeq);
        command.ExecuteNonQuery();
    }

    public void DeleteTurnsFrom(string sessionId, int minUserSeq)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM turns WHERE SessionId = $id AND UserMessageSeq >= $seq";
        command.Parameters.AddWithValue("$id", sessionId);
        command.Parameters.AddWithValue("$seq", minUserSeq);
        command.ExecuteNonQuery();
    }

    public List<MessageRecord> GetMessages(string sessionId)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, SessionId, Seq, Role, BlocksJson, Status, CreatedAt, ModelProfileId, MetaJson FROM messages WHERE SessionId = $id ORDER BY Seq";
        command.Parameters.AddWithValue("$id", sessionId);
        using var reader = command.ExecuteReader();
        var list = new List<MessageRecord>();
        while (reader.Read())
        {
            list.Add(MapMessage(reader));
        }

        return list;
    }

    public MessageRecord? GetMessage(string id)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, SessionId, Seq, Role, BlocksJson, Status, CreatedAt, ModelProfileId, MetaJson FROM messages WHERE Id = $id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? MapMessage(reader) : null;
    }

    public int GetNextSeq(string sessionId)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COALESCE(MAX(Seq), 0) + 1 FROM messages WHERE SessionId = $id";
        command.Parameters.AddWithValue("$id", sessionId);
        return Convert.ToInt32(command.ExecuteScalar());
    }

    public void InsertMessage(MessageRecord message)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO messages (Id, SessionId, Seq, Role, BlocksJson, Status, CreatedAt, ModelProfileId, MetaJson) VALUES ($id, $session, $seq, $role, $blocks, $status, $created, $profile, $meta)";
        command.Parameters.AddWithValue("$id", message.Id);
        command.Parameters.AddWithValue("$session", message.SessionId);
        command.Parameters.AddWithValue("$seq", message.Seq);
        command.Parameters.AddWithValue("$role", message.Role.ToString());
        command.Parameters.AddWithValue("$blocks", JsonSerializer.Serialize(message.Blocks, JsonDefaults.Options));
        command.Parameters.AddWithValue("$status", message.Status.ToString());
        command.Parameters.AddWithValue("$created", message.CreatedAt);
        command.Parameters.AddWithValue("$profile", (object?)message.ModelProfileId ?? DBNull.Value);
        command.Parameters.AddWithValue("$meta", (object?)message.MetaJson ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    public void UpdateMessage(MessageRecord message)
    {
        using var connection = db.Open();
        UpdateMessageCore(connection, null, message);
    }

    public MessageRecord? GetPendingAssistantMessage(string sessionId)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, SessionId, Seq, Role, BlocksJson, Status, CreatedAt, ModelProfileId, MetaJson FROM messages WHERE SessionId = $id AND Status = 'WaitingApproval' ORDER BY Seq DESC LIMIT 1";
        command.Parameters.AddWithValue("$id", sessionId);
        using var reader = command.ExecuteReader();
        return reader.Read() ? MapMessage(reader) : null;
    }

    public void RecoverStreamingMessages()
    {
        using var connection = db.Open();
        using var transaction = connection.BeginTransaction();
        var affected = new List<MessageRecord>();
        using (var select = connection.CreateCommand())
        {
            select.Transaction = transaction;
            select.CommandText = "SELECT Id, SessionId, Seq, Role, BlocksJson, Status, CreatedAt, ModelProfileId, MetaJson FROM messages WHERE Status = 'Streaming'";
            using var reader = select.ExecuteReader();
            while (reader.Read())
            {
                affected.Add(MapMessage(reader));
            }
        }

        foreach (var message in affected)
        {
            message.Status = MessageStatus.Interrupted;
            foreach (var block in message.Blocks.Where(b => b.Kind == BlockKind.Card && b.Decision == "pending"))
            {
                block.Decision = "expired";
            }

            UpdateMessageCore(connection, transaction, message);
        }

        transaction.Commit();
    }

    public TurnRecord? GetLatestTurn(string sessionId)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, SessionId, UserMessageSeq, CompletedAt, SnapshotJson FROM turns WHERE SessionId = $id ORDER BY UserMessageSeq DESC LIMIT 1";
        command.Parameters.AddWithValue("$id", sessionId);
        using var reader = command.ExecuteReader();
        return reader.Read()
            ? new TurnRecord(reader.GetString(0), reader.GetString(1), reader.GetInt32(2), reader.GetInt64(3), reader.GetString(4))
            : null;
    }

    public List<TurnRecord> GetTurns(string sessionId)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, SessionId, UserMessageSeq, CompletedAt, SnapshotJson FROM turns WHERE SessionId = $id ORDER BY UserMessageSeq";
        command.Parameters.AddWithValue("$id", sessionId);
        using var reader = command.ExecuteReader();
        var list = new List<TurnRecord>();
        while (reader.Read())
        {
            list.Add(new TurnRecord(reader.GetString(0), reader.GetString(1), reader.GetInt32(2), reader.GetInt64(3), reader.GetString(4)));
        }

        return list;
    }

    public void SaveTurn(string sessionId, int userMessageSeq, string snapshotJson)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO turns (Id, SessionId, UserMessageSeq, CompletedAt, SnapshotJson) VALUES ($id, $session, $seq, $completed, $snapshot) ON CONFLICT(SessionId, UserMessageSeq) DO UPDATE SET CompletedAt = excluded.CompletedAt, SnapshotJson = excluded.SnapshotJson";
        command.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("N"));
        command.Parameters.AddWithValue("$session", sessionId);
        command.Parameters.AddWithValue("$seq", userMessageSeq);
        command.Parameters.AddWithValue("$completed", NowMs());
        command.Parameters.AddWithValue("$snapshot", snapshotJson);
        command.ExecuteNonQuery();
    }

    public List<SessionRecord> SearchSessions(string query)
    {
        var term = query.Trim();
        if (term.Length == 0)
        {
            return ListSessions();
        }

        var pattern = SqliteUtil.LikePattern(term);
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Title, Origin, WorkspaceId, CreatedAt, UpdatedAt, LastModelProfileId, Pinned FROM sessions WHERE Title LIKE $q ESCAPE '\\' OR EXISTS (SELECT 1 FROM messages m WHERE m.SessionId = sessions.Id AND m.BlocksJson LIKE $q ESCAPE '\\') ORDER BY Pinned DESC, UpdatedAt DESC";
        command.Parameters.AddWithValue("$q", pattern);
        using var reader = command.ExecuteReader();
        var list = new List<SessionRecord>();
        while (reader.Read())
        {
            list.Add(MapSession(reader));
        }

        return list;
    }

    private static void UpdateMessageCore(SqliteConnection connection, SqliteTransaction? transaction, MessageRecord message)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE messages SET BlocksJson = $blocks, Status = $status, ModelProfileId = $profile, MetaJson = $meta WHERE Id = $id";
        command.Parameters.AddWithValue("$blocks", JsonSerializer.Serialize(message.Blocks, JsonDefaults.Options));
        command.Parameters.AddWithValue("$status", message.Status.ToString());
        command.Parameters.AddWithValue("$profile", (object?)message.ModelProfileId ?? DBNull.Value);
        command.Parameters.AddWithValue("$meta", (object?)message.MetaJson ?? DBNull.Value);
        command.Parameters.AddWithValue("$id", message.Id);
        command.ExecuteNonQuery();
    }

    private static SessionRecord MapSession(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(0),
        Title = reader.GetString(1),
        Origin = SqliteUtil.ParseEnum(reader.GetString(2), SessionOrigin.Daily),
        WorkspaceId = reader.IsDBNull(3) ? null : reader.GetString(3),
        CreatedAt = reader.GetInt64(4),
        UpdatedAt = reader.GetInt64(5),
        LastModelProfileId = reader.IsDBNull(6) ? null : reader.GetString(6),
        Pinned = reader.GetInt64(7) != 0,
    };

    private static MessageRecord MapMessage(SqliteDataReader reader)
    {
        List<MessageBlock> blocks;
        try
        {
            blocks = JsonSerializer.Deserialize<List<MessageBlock>>(reader.GetString(4), JsonDefaults.Options) ?? [];
        }
        catch (JsonException)
        {
            blocks = [new MessageBlock { Kind = BlockKind.Error, Text = "消息内容解析失败（数据可能已损坏）。" }];
        }

        return new MessageRecord
        {
            Id = reader.GetString(0),
            SessionId = reader.GetString(1),
            Seq = reader.GetInt32(2),
            Role = SqliteUtil.ParseEnum(reader.GetString(3), MessageRole.Assistant),
            Blocks = blocks,
            Status = SqliteUtil.ParseEnum(reader.GetString(5), MessageStatus.Interrupted),
            CreatedAt = reader.GetInt64(6),
            ModelProfileId = reader.IsDBNull(7) ? null : reader.GetString(7),
            MetaJson = reader.IsDBNull(8) ? null : reader.GetString(8),
        };
    }
}
