using Microsoft.Data.Sqlite;
using Mochi.Core.Domain;

namespace Mochi.Core.Storage.Repositories;

public sealed class ApprovalRepository(Database db)
{
    internal void AddPending(SqliteConnection connection, SqliteTransaction transaction, ApprovalEntry entry)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO approvals (id, conversation_id, message_id, request_id, tool_name, risk, args_json, request_json, mode, decision, scope, reason, created_at, decided_at)
            VALUES ($id, $cid, $mid, $rid, $tool, $risk, $args, $req, $mode, NULL, NULL, NULL, $created, NULL)
            """;
        command.Parameters.AddWithValue("$id", entry.Id);
        command.Parameters.AddWithValue("$cid", entry.ConversationId);
        command.Parameters.AddWithValue("$mid", entry.MessageId);
        command.Parameters.AddWithValue("$rid", entry.RequestId);
        command.Parameters.AddWithValue("$tool", entry.ToolName);
        command.Parameters.AddWithValue("$risk", entry.Risk.ToString());
        command.Parameters.AddWithValue("$args", entry.ArgsJson);
        command.Parameters.AddWithValue("$req", entry.RequestJson);
        command.Parameters.AddWithValue("$mode", entry.Mode.ToString());
        command.Parameters.AddWithValue("$created", entry.CreatedAt);
        command.ExecuteNonQuery();
    }

    public ApprovalEntry? GetByRequestId(string conversationId, string requestId)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, conversation_id, message_id, request_id, tool_name, risk, args_json, request_json, mode, decision, scope, reason, created_at, decided_at
            FROM approvals WHERE conversation_id = $cid AND request_id = $rid LIMIT 1
            """;
        command.Parameters.AddWithValue("$cid", conversationId);
        command.Parameters.AddWithValue("$rid", requestId);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public List<ApprovalEntry> ListPending(string conversationId)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, conversation_id, message_id, request_id, tool_name, risk, args_json, request_json, mode, decision, scope, reason, created_at, decided_at
            FROM approvals WHERE conversation_id = $cid AND decision IS NULL ORDER BY created_at ASC
            """;
        command.Parameters.AddWithValue("$cid", conversationId);
        using var reader = command.ExecuteReader();
        var list = new List<ApprovalEntry>();
        while (reader.Read())
        {
            list.Add(Map(reader));
        }

        return list;
    }

    public List<ApprovalEntry> ListByConversation(string conversationId)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, conversation_id, message_id, request_id, tool_name, risk, args_json, request_json, mode, decision, scope, reason, created_at, decided_at
            FROM approvals WHERE conversation_id = $cid ORDER BY created_at DESC
            """;
        command.Parameters.AddWithValue("$cid", conversationId);
        using var reader = command.ExecuteReader();
        var list = new List<ApprovalEntry>();
        while (reader.Read())
        {
            list.Add(Map(reader));
        }

        return list;
    }

    public void RecordDecision(string id, ApprovalDecision decision, ApprovalScope scope, string? reason = null)
        => SqliteExecutor.Execute(db,
            "UPDATE approvals SET decision = $decision, scope = $scope, reason = $reason, decided_at = $now WHERE id = $id",
            command =>
            {
                command.Parameters.AddWithValue("$decision", decision == ApprovalDecision.Approved ? "approved" : "denied");
                command.Parameters.AddWithValue("$scope", scope.ToString().ToLowerInvariant());
                command.Parameters.AddWithValue("$reason", (object?)reason ?? DBNull.Value);
                command.Parameters.AddWithValue("$now", SqliteUtil.NowMs());
                command.Parameters.AddWithValue("$id", id);
            });

    public void RecordDecisions(IEnumerable<string> ids, ApprovalDecision decision, ApprovalScope scope, string? reason = null)
        => UpdateDecisionTexts(ids, decision == ApprovalDecision.Approved ? "approved" : "denied", scope.ToString().ToLowerInvariant(), reason);

    public void ExpireDecisions(IEnumerable<string> ids, string? reason = null)
        => UpdateDecisionTexts(ids, "expired", "once", reason);

    private void UpdateDecisionTexts(IEnumerable<string> ids, string decisionText, string scopeText, string? reason)
    {
        var idList = ids.ToList();
        if (idList.Count == 0)
        {
            return;
        }

        var now = SqliteUtil.NowMs();
        SqliteExecutor.InTransaction(db, (connection, transaction) =>
        {
            foreach (var id in idList)
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "UPDATE approvals SET decision = $decision, scope = $scope, reason = $reason, decided_at = $now WHERE id = $id AND decision IS NULL";
                command.Parameters.AddWithValue("$decision", decisionText);
                command.Parameters.AddWithValue("$scope", scopeText);
                command.Parameters.AddWithValue("$reason", (object?)reason ?? DBNull.Value);
                command.Parameters.AddWithValue("$now", now);
                command.Parameters.AddWithValue("$id", id);
                command.ExecuteNonQuery();
            }
        });
    }

    private static ApprovalEntry Map(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetString(1),
        reader.GetString(2),
        reader.GetString(3),
        reader.GetString(4),
        SqliteUtil.ParseEnum(reader.GetString(5), ToolRisk.High),
        reader.GetString(6),
        reader.GetString(7),
        SqliteUtil.ParseEnum(reader.GetString(8), AppMode.Daily),
        reader.IsDBNull(9) ? null : reader.GetString(9),
        reader.IsDBNull(10) ? null : reader.GetString(10),
        reader.IsDBNull(11) ? null : reader.GetString(11),
        reader.GetInt64(12),
        reader.IsDBNull(13) ? null : reader.GetInt64(13));
}
