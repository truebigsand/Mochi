using Microsoft.Data.Sqlite;

namespace Mochi.Core.Storage;

public sealed class Database
{
    public const int SchemaVersion = 1;
    private readonly string _connectionString;

    public Database(string path)
    {
        Path = path;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
        }.ToString();
    }

    public string Path { get; }

    public SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        connection.DefaultTimeout = 5;
        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;";
        pragma.ExecuteNonQuery();
        return connection;
    }

    public void Initialize()
    {
        var dir = System.IO.Path.GetDirectoryName(Path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        using var connection = Open();
        using (var mode = connection.CreateCommand())
        {
            mode.CommandText = "PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL;";
            mode.ExecuteNonQuery();
        }

        using (var ddl = connection.CreateCommand())
        {
            ddl.CommandText = SchemaSql;
            ddl.ExecuteNonQuery();
        }

        EnsureColumn(connection, "captures", "attachment_name", "TEXT NULL");
        EnsureColumn(connection, "captures", "media_type", "TEXT NULL");
        EnsureColumn(connection, "notes", "attachment_path", "TEXT NULL");
        EnsureColumn(connection, "notes", "attachment_name", "TEXT NULL");
        EnsureColumn(connection, "notes", "media_type", "TEXT NULL");
        EnsureColumn(connection, "todos", "attachment_path", "TEXT NULL");
        EnsureColumn(connection, "todos", "attachment_name", "TEXT NULL");
        EnsureColumn(connection, "todos", "media_type", "TEXT NULL");

        using var setVersion = connection.CreateCommand();
        setVersion.CommandText = $"PRAGMA user_version = {SchemaVersion};";
        setVersion.ExecuteNonQuery();
    }

    private static void EnsureColumn(SqliteConnection connection, string table, string column, string definition)
    {
        using var info = connection.CreateCommand();
        info.CommandText = $"PRAGMA table_info({table})";
        using var reader = info.ExecuteReader();
        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }

        reader.Close();
        using var alter = connection.CreateCommand();
        alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {definition}";
        alter.ExecuteNonQuery();
    }

    public void BackupTo(string targetPath)
    {
        var fullTarget = System.IO.Path.GetFullPath(targetPath);
        var tempPath = fullTarget + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        try
        {
            using var connection = Open();
            connection.DefaultTimeout = 60;
            using var command = connection.CreateCommand();
            command.CommandTimeout = 60;
            command.CommandText = "VACUUM INTO $path";
            command.Parameters.AddWithValue("$path", tempPath);
            command.ExecuteNonQuery();
            File.Move(tempPath, fullTarget, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (IOException)
                {
                }
            }
        }
    }

    private const string SchemaSql = """
        CREATE TABLE IF NOT EXISTS workspaces (
            id TEXT PRIMARY KEY,
            name TEXT NOT NULL,
            root_path TEXT NOT NULL,
            created_at INTEGER NOT NULL);

        CREATE TABLE IF NOT EXISTS providers (
            id TEXT PRIMARY KEY,
            name TEXT NOT NULL,
            kind TEXT NOT NULL,
            base_url TEXT NOT NULL,
            model TEXT NOT NULL,
            api_key_enc TEXT NOT NULL,
            hosted_search INTEGER NOT NULL DEFAULT 0,
            is_default INTEGER NOT NULL DEFAULT 0,
            created_at INTEGER NOT NULL,
            updated_at INTEGER NOT NULL);

        CREATE TABLE IF NOT EXISTS conversations (
            id TEXT PRIMARY KEY,
            title TEXT NOT NULL,
            mode TEXT NOT NULL,
            origin TEXT NOT NULL,
            workspace_id TEXT NULL REFERENCES workspaces(id) ON DELETE SET NULL,
            provider_id TEXT NULL REFERENCES providers(id) ON DELETE SET NULL,
            pinned INTEGER NOT NULL DEFAULT 0,
            snapshot_json TEXT NULL,
            enabled_tool_groups_json TEXT NULL,
            created_at INTEGER NOT NULL,
            updated_at INTEGER NOT NULL);
        CREATE INDEX IF NOT EXISTS ix_conversations_mode_updated ON conversations (mode, pinned DESC, updated_at DESC);

        CREATE TABLE IF NOT EXISTS messages (
            id TEXT PRIMARY KEY,
            conversation_id TEXT NOT NULL REFERENCES conversations(id) ON DELETE CASCADE,
            seq INTEGER NOT NULL,
            role TEXT NOT NULL,
            status TEXT NOT NULL,
            blocks_json TEXT NOT NULL,
            provider_id TEXT NULL,
            created_at INTEGER NOT NULL);
        CREATE INDEX IF NOT EXISTS ix_messages_conv_seq ON messages (conversation_id, seq);

        CREATE TABLE IF NOT EXISTS turns (
            id TEXT PRIMARY KEY,
            conversation_id TEXT NOT NULL REFERENCES conversations(id) ON DELETE CASCADE,
            user_seq INTEGER NOT NULL,
            snapshot_json TEXT NOT NULL,
            completed_at INTEGER NOT NULL);
        CREATE UNIQUE INDEX IF NOT EXISTS ix_turns_conv_seq ON turns (conversation_id, user_seq);

        CREATE TABLE IF NOT EXISTS approvals (
            id TEXT PRIMARY KEY,
            conversation_id TEXT NOT NULL REFERENCES conversations(id) ON DELETE CASCADE,
            message_id TEXT NOT NULL,
            request_id TEXT NOT NULL,
            tool_name TEXT NOT NULL,
            risk TEXT NOT NULL,
            args_json TEXT NOT NULL,
            request_json TEXT NOT NULL,
            mode TEXT NOT NULL,
            decision TEXT NULL,
            scope TEXT NULL,
            reason TEXT NULL,
            created_at INTEGER NOT NULL,
            decided_at INTEGER NULL);
        CREATE INDEX IF NOT EXISTS ix_approvals_conv ON approvals (conversation_id);

        CREATE TABLE IF NOT EXISTS captures (
            id TEXT PRIMARY KEY,
            source TEXT NOT NULL,
            text TEXT NOT NULL,
            attachment_path TEXT NULL,
            tags TEXT NULL,
            created_at INTEGER NOT NULL,
            updated_at INTEGER NOT NULL,
            attachment_name TEXT NULL,
            media_type TEXT NULL);
        CREATE INDEX IF NOT EXISTS ix_captures_created ON captures (created_at DESC);

        CREATE TABLE IF NOT EXISTS notes (
            id TEXT PRIMARY KEY,
            title TEXT NOT NULL,
            body_md TEXT NOT NULL,
            tags TEXT NULL,
            source_conversation_id TEXT NULL,
            created_at INTEGER NOT NULL,
            updated_at INTEGER NOT NULL,
            attachment_path TEXT NULL,
            attachment_name TEXT NULL,
            media_type TEXT NULL);
        CREATE INDEX IF NOT EXISTS ix_notes_updated ON notes (updated_at DESC);

        CREATE TABLE IF NOT EXISTS todos (
            id TEXT PRIMARY KEY,
            title TEXT NOT NULL,
            details TEXT NULL,
            status TEXT NOT NULL,
            due_at INTEGER NULL,
            tags TEXT NULL,
            source_conversation_id TEXT NULL,
            created_at INTEGER NOT NULL,
            completed_at INTEGER NULL,
            attachment_path TEXT NULL,
            attachment_name TEXT NULL,
            media_type TEXT NULL);

        CREATE TABLE IF NOT EXISTS slash_commands (
            id TEXT PRIMARY KEY,
            name TEXT NOT NULL,
            description TEXT NOT NULL,
            prompt TEXT NOT NULL,
            builtin INTEGER NOT NULL DEFAULT 0,
            created_at INTEGER NOT NULL,
            updated_at INTEGER NOT NULL);

        CREATE TABLE IF NOT EXISTS agent_templates (
            id TEXT PRIMARY KEY,
            name TEXT NOT NULL,
            description TEXT NOT NULL,
            instructions TEXT NOT NULL,
            provider_id TEXT NULL REFERENCES providers(id) ON DELETE SET NULL,
            created_at INTEGER NOT NULL,
            updated_at INTEGER NOT NULL);

        CREATE TABLE IF NOT EXISTS mcp_servers (
            id TEXT PRIMARY KEY,
            name TEXT NOT NULL,
            transport TEXT NOT NULL,
            command TEXT NULL,
            args_json TEXT NULL,
            url TEXT NULL,
            headers_enc TEXT NULL,
            env_enc TEXT NULL,
            auto_allow_json TEXT NULL,
            enabled INTEGER NOT NULL DEFAULT 1,
            created_at INTEGER NOT NULL);

        CREATE TABLE IF NOT EXISTS tool_rules (
            tool_name TEXT PRIMARY KEY,
            policy TEXT NOT NULL,
            updated_at INTEGER NOT NULL);

        CREATE TABLE IF NOT EXISTS settings (
            key TEXT PRIMARY KEY,
            value_json TEXT NOT NULL);
        """;
}
