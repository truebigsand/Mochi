using Microsoft.Data.Sqlite;

namespace Mochi.Core.Data;

public sealed class MochiDb
{
    private readonly string _connectionString;

    public MochiDb(string path)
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
        return connection;
    }

    public void Initialize()
    {
        var directory = System.IO.Path.GetDirectoryName(Path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        using var connection = Open();
        using (var pragma = connection.CreateCommand())
        {
            pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA busy_timeout=5000;";
            pragma.ExecuteNonQuery();
        }

        using var command = connection.CreateCommand();
        command.CommandText = Schema;
        command.ExecuteNonQuery();

        using var versionCommand = connection.CreateCommand();
        versionCommand.CommandText = "PRAGMA user_version;";
        var version = Convert.ToInt32(versionCommand.ExecuteScalar());
        if (version < CurrentSchemaVersion)
        {
            using var setVersion = connection.CreateCommand();
            setVersion.CommandText = $"PRAGMA user_version = {CurrentSchemaVersion};";
            setVersion.ExecuteNonQuery();
        }
    }

    private const int CurrentSchemaVersion = 1;

    private const string Schema = """
        CREATE TABLE IF NOT EXISTS workspaces (
            Id TEXT PRIMARY KEY,
            Name TEXT NOT NULL,
            RootPath TEXT NOT NULL,
            CreatedAt INTEGER NOT NULL);

        CREATE TABLE IF NOT EXISTS sessions (
            Id TEXT PRIMARY KEY,
            Title TEXT NOT NULL,
            Origin TEXT NOT NULL,
            WorkspaceId TEXT NULL,
            CreatedAt INTEGER NOT NULL,
            UpdatedAt INTEGER NOT NULL,
            LastModelProfileId TEXT NULL,
            Pinned INTEGER NOT NULL DEFAULT 0,
            CurrentSnapshotJson TEXT NULL);

        CREATE TABLE IF NOT EXISTS turns (
            Id TEXT PRIMARY KEY,
            SessionId TEXT NOT NULL,
            UserMessageSeq INTEGER NOT NULL,
            CompletedAt INTEGER NOT NULL,
            SnapshotJson TEXT NOT NULL);
        CREATE UNIQUE INDEX IF NOT EXISTS IX_turns_session_seq ON turns (SessionId, UserMessageSeq);

        CREATE TABLE IF NOT EXISTS messages (
            Id TEXT PRIMARY KEY,
            SessionId TEXT NOT NULL,
            Seq INTEGER NOT NULL,
            Role TEXT NOT NULL,
            BlocksJson TEXT NOT NULL,
            Status TEXT NOT NULL,
            CreatedAt INTEGER NOT NULL,
            ModelProfileId TEXT NULL,
            MetaJson TEXT NULL);
        CREATE INDEX IF NOT EXISTS IX_messages_session_seq ON messages (SessionId, Seq);

        CREATE TABLE IF NOT EXISTS approvals (
            Id TEXT PRIMARY KEY,
            SessionId TEXT NOT NULL,
            MessageId TEXT NOT NULL,
            RequestId TEXT NOT NULL,
            ToolName TEXT NOT NULL,
            ArgsJson TEXT NOT NULL,
            RequestJson TEXT NOT NULL,
            Mode TEXT NOT NULL,
            Decision TEXT NULL,
            Scope TEXT NULL,
            Reason TEXT NULL,
            CreatedAt INTEGER NOT NULL,
            DecidedAt INTEGER NULL);
        CREATE INDEX IF NOT EXISTS IX_approvals_session ON approvals (SessionId);

        CREATE TABLE IF NOT EXISTS fragments (
            Id TEXT PRIMARY KEY,
            Source TEXT NOT NULL,
            Text TEXT NOT NULL,
            FileRef TEXT NULL,
            Tags TEXT NULL,
            CreatedAt INTEGER NOT NULL,
            UpdatedAt INTEGER NOT NULL);

        CREATE TABLE IF NOT EXISTS notes (
            Id TEXT PRIMARY KEY,
            Title TEXT NOT NULL,
            ContentMd TEXT NOT NULL,
            Tags TEXT NULL,
            SourceSessionId TEXT NULL,
            CreatedAt INTEGER NOT NULL,
            UpdatedAt INTEGER NOT NULL);

        CREATE TABLE IF NOT EXISTS todos (
            Id TEXT PRIMARY KEY,
            Title TEXT NOT NULL,
            Notes TEXT NULL,
            Status TEXT NOT NULL,
            DueDate INTEGER NULL,
            Tags TEXT NULL,
            SourceSessionId TEXT NULL,
            CreatedAt INTEGER NOT NULL,
            CompletedAt INTEGER NULL);

        CREATE TABLE IF NOT EXISTS agent_templates (
            Id TEXT PRIMARY KEY,
            Name TEXT NOT NULL,
            Description TEXT NOT NULL,
            Instructions TEXT NOT NULL,
            ToolCategories TEXT NOT NULL,
            ModelProfileId TEXT NULL,
            CreatedAt INTEGER NOT NULL,
            UpdatedAt INTEGER NOT NULL);

        CREATE TABLE IF NOT EXISTS slash_commands (
            Id TEXT PRIMARY KEY,
            Name TEXT NOT NULL,
            Description TEXT NOT NULL,
            Prompt TEXT NOT NULL,
            Builtin INTEGER NOT NULL DEFAULT 0,
            CreatedAt INTEGER NOT NULL,
            UpdatedAt INTEGER NOT NULL);

        CREATE TABLE IF NOT EXISTS provider_profiles (
            Id TEXT PRIMARY KEY,
            Name TEXT NOT NULL,
            Kind TEXT NOT NULL,
            BaseUrl TEXT NOT NULL,
            ApiKeyProtected TEXT NOT NULL,
            Model TEXT NOT NULL,
            ExtraJson TEXT NULL,
            HostedSearch INTEGER NOT NULL DEFAULT 0,
            CreatedAt INTEGER NOT NULL,
            UpdatedAt INTEGER NOT NULL);

        CREATE TABLE IF NOT EXISTS tool_policies (
            ToolName TEXT PRIMARY KEY,
            Policy TEXT NOT NULL,
            UpdatedAt INTEGER NOT NULL);

        CREATE TABLE IF NOT EXISTS mcp_servers (
            Id TEXT PRIMARY KEY,
            Name TEXT NOT NULL,
            Transport TEXT NOT NULL,
            Command TEXT NULL,
            ArgsJson TEXT NULL,
            Url TEXT NULL,
            HeadersProtectedJson TEXT NULL,
            EnvProtectedJson TEXT NULL,
            Enabled INTEGER NOT NULL DEFAULT 1,
            AutoAllowToolsJson TEXT NULL,
            CreatedAt INTEGER NOT NULL);

        CREATE TABLE IF NOT EXISTS settings (
            Key TEXT PRIMARY KEY,
            ValueJson TEXT NOT NULL);

        CREATE TABLE IF NOT EXISTS subagent_tasks (
            Id TEXT PRIMARY KEY,
            SessionId TEXT NOT NULL,
            TemplateName TEXT NOT NULL,
            Task TEXT NOT NULL,
            Status TEXT NOT NULL,
            Result TEXT NULL,
            CreatedAt INTEGER NOT NULL,
            CompletedAt INTEGER NULL);
        """;
}
