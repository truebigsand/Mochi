using Microsoft.Data.Sqlite;
using Mochi.Core.Domain;

namespace Mochi.Core.Storage.Repositories;

public sealed class WorkspaceRepository(Database db)
{
    public Workspace Add(string name, string rootPath)
    {
        var full = Path.GetFullPath(rootPath.Trim());
        var trimmed = name.Trim();
        if (trimmed.Length == 0)
        {
            throw new ArgumentException("工作区名称不能为空。");
        }

        var workspace = new Workspace(Guid.NewGuid().ToString("N"), trimmed, full, SqliteUtil.NowMs());
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO workspaces (id, name, root_path, created_at) VALUES ($id, $name, $root, $created)";
        command.Parameters.AddWithValue("$id", workspace.Id);
        command.Parameters.AddWithValue("$name", workspace.Name);
        command.Parameters.AddWithValue("$root", workspace.RootPath);
        command.Parameters.AddWithValue("$created", workspace.CreatedAt);
        command.ExecuteNonQuery();
        return workspace;
    }

    public void Rename(string id, string name)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0)
        {
            throw new ArgumentException("工作区名称不能为空。");
        }

        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE workspaces SET name = $name WHERE id = $id";
        command.Parameters.AddWithValue("$name", trimmed);
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    public void Delete(string id)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM workspaces WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    public List<Workspace> List()
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, name, root_path, created_at FROM workspaces ORDER BY created_at ASC";
        using var reader = command.ExecuteReader();
        var list = new List<Workspace>();
        while (reader.Read())
        {
            list.Add(Map(reader));
        }

        return list;
    }

    public Workspace? Get(string id)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, name, root_path, created_at FROM workspaces WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    private static Workspace Map(SqliteDataReader reader)
        => new(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetInt64(3));
}
