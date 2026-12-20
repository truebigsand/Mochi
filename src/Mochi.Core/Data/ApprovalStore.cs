using Microsoft.Data.Sqlite;

namespace Mochi.Core.Data;

public sealed class ApprovalStore(MochiDb db)
{
    public PendingApprovalRecord AddPending(string sessionId, string messageId, string requestId, string toolName, string argsJson, string requestJson, AgentMode mode)
    {
        using var connection = db.Open();
        return AddPending(connection, null, sessionId, messageId, requestId, toolName, argsJson, requestJson, mode);
    }

    internal static PendingApprovalRecord AddPending(SqliteConnection connection, SqliteTransaction? transaction, string sessionId, string messageId, string requestId, string toolName, string argsJson, string requestJson, AgentMode mode)
    {
        var record = new PendingApprovalRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            SessionId = sessionId,
            MessageId = messageId,
            RequestId = requestId,
            ToolName = toolName,
            ArgsJson = argsJson,
            RequestJson = requestJson,
            Mode = mode,
            CreatedAt = SqliteUtil.NowMs(),
        };

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO approvals (Id, SessionId, MessageId, RequestId, ToolName, ArgsJson, RequestJson, Mode, Decision, Scope, Reason, CreatedAt, DecidedAt) VALUES ($id, $session, $message, $request, $tool, $args, $json, $mode, NULL, NULL, NULL, $created, NULL)";
        command.Parameters.AddWithValue("$id", record.Id);
        command.Parameters.AddWithValue("$session", record.SessionId);
        command.Parameters.AddWithValue("$message", record.MessageId);
        command.Parameters.AddWithValue("$request", record.RequestId);
        command.Parameters.AddWithValue("$tool", record.ToolName);
        command.Parameters.AddWithValue("$args", record.ArgsJson);
        command.Parameters.AddWithValue("$json", record.RequestJson);
        command.Parameters.AddWithValue("$mode", record.Mode.ToString());
        command.Parameters.AddWithValue("$created", record.CreatedAt);
        command.ExecuteNonQuery();
        return record;
    }

    public PendingApprovalRecord? GetPending(string requestId)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, SessionId, MessageId, RequestId, ToolName, ArgsJson, RequestJson, Mode, Decision, Scope, Reason, CreatedAt, DecidedAt FROM approvals WHERE RequestId = $request AND Decision IS NULL ORDER BY CreatedAt DESC LIMIT 1";
        command.Parameters.AddWithValue("$request", requestId);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public List<PendingApprovalRecord> GetPendingForSession(string sessionId)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, SessionId, MessageId, RequestId, ToolName, ArgsJson, RequestJson, Mode, Decision, Scope, Reason, CreatedAt, DecidedAt FROM approvals WHERE SessionId = $session AND Decision IS NULL ORDER BY CreatedAt";
        command.Parameters.AddWithValue("$session", sessionId);
        using var reader = command.ExecuteReader();
        var list = new List<PendingApprovalRecord>();
        while (reader.Read())
        {
            list.Add(Map(reader));
        }

        return list;
    }

    public void Decide(string requestId, ApprovalDecision decision, ApprovalScope scope, string? reason)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE approvals SET Decision = $decision, Scope = $scope, Reason = $reason, DecidedAt = $now WHERE RequestId = $request AND Decision IS NULL";
        command.Parameters.AddWithValue("$decision", decision.ToString());
        command.Parameters.AddWithValue("$scope", scope.ToString());
        command.Parameters.AddWithValue("$reason", (object?)reason ?? DBNull.Value);
        command.Parameters.AddWithValue("$now", SqliteUtil.NowMs());
        command.Parameters.AddWithValue("$request", requestId);
        command.ExecuteNonQuery();
    }

    public void CancelPendingForSession(string sessionId)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM approvals WHERE SessionId = $session AND Decision IS NULL";
        command.Parameters.AddWithValue("$session", sessionId);
        command.ExecuteNonQuery();
    }

    private static PendingApprovalRecord Map(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(0),
        SessionId = reader.GetString(1),
        MessageId = reader.GetString(2),
        RequestId = reader.GetString(3),
        ToolName = reader.GetString(4),
        ArgsJson = reader.GetString(5),
        RequestJson = reader.GetString(6),
        Mode = SqliteUtil.ParseEnum(reader.GetString(7), AgentMode.Daily),
        Decision = reader.IsDBNull(8) ? null : SqliteUtil.ParseEnum(reader.GetString(8), ApprovalDecision.Denied),
        Scope = reader.IsDBNull(9) ? null : SqliteUtil.ParseEnum(reader.GetString(9), ApprovalScope.Once),
        Reason = reader.IsDBNull(10) ? null : reader.GetString(10),
        CreatedAt = reader.GetInt64(11),
        DecidedAt = reader.IsDBNull(12) ? null : reader.GetInt64(12),
    };
}
