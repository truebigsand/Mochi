using Microsoft.Data.Sqlite;

namespace Mochi.Core.Data;

public sealed class WorkspaceStore(MochiDb db)
{
    public WorkspaceRecord Add(string name, string rootPath)
    {
        var record = new WorkspaceRecord(Guid.NewGuid().ToString("N"), name.Trim(), Path.GetFullPath(rootPath), SqliteUtil.NowMs());
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO workspaces (Id, Name, RootPath, CreatedAt) VALUES ($id, $name, $root, $created)";
        command.Parameters.AddWithValue("$id", record.Id);
        command.Parameters.AddWithValue("$name", record.Name);
        command.Parameters.AddWithValue("$root", record.RootPath);
        command.Parameters.AddWithValue("$created", record.CreatedAt);
        command.ExecuteNonQuery();
        return record;
    }

    public WorkspaceRecord? Get(string id)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Name, RootPath, CreatedAt FROM workspaces WHERE Id = $id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? new WorkspaceRecord(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetInt64(3)) : null;
    }

    public List<WorkspaceRecord> List()
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Name, RootPath, CreatedAt FROM workspaces ORDER BY CreatedAt";
        using var reader = command.ExecuteReader();
        var list = new List<WorkspaceRecord>();
        while (reader.Read())
        {
            list.Add(new WorkspaceRecord(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetInt64(3)));
        }

        return list;
    }

    public void Update(WorkspaceRecord workspace)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE workspaces SET Name = $name, RootPath = $root WHERE Id = $id";
        command.Parameters.AddWithValue("$name", workspace.Name);
        command.Parameters.AddWithValue("$root", Path.GetFullPath(workspace.RootPath));
        command.Parameters.AddWithValue("$id", workspace.Id);
        command.ExecuteNonQuery();
    }

    public void Delete(string id)
    {
        using var connection = db.Open();
        using var transaction = connection.BeginTransaction();
        using (var clear = connection.CreateCommand())
        {
            clear.Transaction = transaction;
            clear.CommandText = "UPDATE sessions SET WorkspaceId = NULL WHERE WorkspaceId = $id";
            clear.Parameters.AddWithValue("$id", id);
            clear.ExecuteNonQuery();
        }

        using (var delete = connection.CreateCommand())
        {
            delete.Transaction = transaction;
            delete.CommandText = "DELETE FROM workspaces WHERE Id = $id";
            delete.Parameters.AddWithValue("$id", id);
            delete.ExecuteNonQuery();
        }

        transaction.Commit();
    }
}
