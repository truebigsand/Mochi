using Microsoft.Data.Sqlite;
using Mochi.Core.Domain;
using Mochi.Core.Security;

namespace Mochi.Core.Storage.Repositories;

public sealed class ProviderRepository(Database db, SecretBox secrets)
{
    public ProviderProfile Add(
        string name,
        ProviderKind kind,
        string baseUrl,
        string model,
        string apiKey,
        bool hostedSearch = false,
        bool? setAsDefault = null)
    {
        var now = SqliteUtil.NowMs();
        using var connection = db.Open();
        using var transaction = connection.BeginTransaction();
        var makeDefault = setAsDefault ?? !HasAnyDefault(connection, transaction);
        if (makeDefault)
        {
            ClearDefault(connection, transaction);
        }

        var profile = new ProviderProfile
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = name.Trim(),
            Kind = kind,
            BaseUrl = baseUrl.Trim(),
            Model = model.Trim(),
            ApiKeyProtected = secrets.Protect(apiKey),
            HostedSearch = hostedSearch,
            IsDefault = makeDefault,
            CreatedAt = now,
            UpdatedAt = now,
        };

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO providers (id, name, kind, base_url, model, api_key_enc, hosted_search, is_default, created_at, updated_at)
            VALUES ($id, $name, $kind, $base, $model, $key, $hosted, $default, $created, $updated)
            """;
        command.Parameters.AddWithValue("$id", profile.Id);
        command.Parameters.AddWithValue("$name", profile.Name);
        command.Parameters.AddWithValue("$kind", profile.Kind.ToString());
        command.Parameters.AddWithValue("$base", profile.BaseUrl);
        command.Parameters.AddWithValue("$model", profile.Model);
        command.Parameters.AddWithValue("$key", profile.ApiKeyProtected);
        command.Parameters.AddWithValue("$hosted", profile.HostedSearch ? 1 : 0);
        command.Parameters.AddWithValue("$default", profile.IsDefault ? 1 : 0);
        command.Parameters.AddWithValue("$created", profile.CreatedAt);
        command.Parameters.AddWithValue("$updated", profile.UpdatedAt);
        command.ExecuteNonQuery();
        transaction.Commit();
        return profile;
    }

    public void Update(ProviderProfile profile, string? newApiKey = null)
    {
        if (newApiKey is not null)
        {
            profile.ApiKeyProtected = secrets.Protect(newApiKey);
        }

        profile.UpdatedAt = SqliteUtil.NowMs();
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE providers
            SET name = $name, kind = $kind, base_url = $base, model = $model, api_key_enc = $key,
                hosted_search = $hosted, updated_at = $updated
            WHERE id = $id
            """;
        command.Parameters.AddWithValue("$name", profile.Name.Trim());
        command.Parameters.AddWithValue("$kind", profile.Kind.ToString());
        command.Parameters.AddWithValue("$base", profile.BaseUrl.Trim());
        command.Parameters.AddWithValue("$model", profile.Model.Trim());
        command.Parameters.AddWithValue("$key", profile.ApiKeyProtected);
        command.Parameters.AddWithValue("$hosted", profile.HostedSearch ? 1 : 0);
        command.Parameters.AddWithValue("$updated", profile.UpdatedAt);
        command.Parameters.AddWithValue("$id", profile.Id);
        command.ExecuteNonQuery();
    }

    public void SetDefault(string id)
    {
        SqliteExecutor.InTransaction(db, (connection, transaction) =>
        {
            using (var check = connection.CreateCommand())
            {
                check.Transaction = transaction;
                check.CommandText = "SELECT 1 FROM providers WHERE id = $id LIMIT 1";
                check.Parameters.AddWithValue("$id", id);
                if (check.ExecuteScalar() is null)
                {
                    throw new InvalidOperationException("找不到指定的模型配置。");
                }
            }

            ClearDefault(connection, transaction);
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "UPDATE providers SET is_default = 1 WHERE id = $id";
            command.Parameters.AddWithValue("$id", id);
            command.ExecuteNonQuery();
        });
    }

    public void Delete(string id)
    {
        SqliteExecutor.InTransaction(db, (connection, transaction) =>
        {
            var wasDefault = false;
            using (var check = connection.CreateCommand())
            {
                check.Transaction = transaction;
                check.CommandText = "SELECT is_default FROM providers WHERE id = $id LIMIT 1";
                check.Parameters.AddWithValue("$id", id);
                if (check.ExecuteScalar() is long flag)
                {
                    wasDefault = flag != 0;
                }
            }

            using (var del = connection.CreateCommand())
            {
                del.Transaction = transaction;
                del.CommandText = "DELETE FROM providers WHERE id = $id";
                del.Parameters.AddWithValue("$id", id);
                del.ExecuteNonQuery();
            }

            if (wasDefault)
            {
                using var promote = connection.CreateCommand();
                promote.Transaction = transaction;
                promote.CommandText = """
                    UPDATE providers SET is_default = 1
                    WHERE id = (SELECT id FROM providers ORDER BY created_at ASC LIMIT 1)
                    """;
                promote.ExecuteNonQuery();
            }
        });
    }

    public List<ProviderProfile> List()
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, name, kind, base_url, model, api_key_enc, hosted_search, is_default, created_at, updated_at
            FROM providers ORDER BY is_default DESC, created_at ASC
            """;
        using var reader = command.ExecuteReader();
        var list = new List<ProviderProfile>();
        while (reader.Read())
        {
            list.Add(Map(reader));
        }

        return list;
    }

    public ProviderProfile? Get(string id)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, name, kind, base_url, model, api_key_enc, hosted_search, is_default, created_at, updated_at
            FROM providers WHERE id = $id
            """;
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public ProviderProfile? GetDefault()
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, name, kind, base_url, model, api_key_enc, hosted_search, is_default, created_at, updated_at
            FROM providers WHERE is_default = 1 LIMIT 1
            """;
        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public bool TryGetApiKey(string id, out string apiKey, out string? error)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT api_key_enc FROM providers WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        var value = command.ExecuteScalar();
        if (value is not string enc)
        {
            apiKey = "";
            error = null;
            return true;
        }

        return secrets.TryUnprotect(enc, out apiKey, out error);
    }

    public string GetApiKey(string id)
    {
        if (!TryGetApiKey(id, out var key, out var error))
        {
            throw new InvalidOperationException(error);
        }

        return key;
    }

    private static bool HasAnyDefault(SqliteConnection connection, SqliteTransaction transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT 1 FROM providers WHERE is_default = 1 LIMIT 1";
        return command.ExecuteScalar() is not null;
    }

    private static void ClearDefault(SqliteConnection connection, SqliteTransaction transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE providers SET is_default = 0 WHERE is_default = 1";
        command.ExecuteNonQuery();
    }

    private static ProviderProfile Map(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(0),
        Name = reader.GetString(1),
        Kind = SqliteUtil.ParseEnum(reader.GetString(2), ProviderKind.OpenAICompatible),
        BaseUrl = reader.GetString(3),
        Model = reader.GetString(4),
        ApiKeyProtected = reader.GetString(5),
        HostedSearch = reader.GetInt64(6) != 0,
        IsDefault = reader.GetInt64(7) != 0,
        CreatedAt = reader.GetInt64(8),
        UpdatedAt = reader.GetInt64(9),
    };
}
