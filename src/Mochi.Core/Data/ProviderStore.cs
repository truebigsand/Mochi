using Mochi.Core.Security;
using Microsoft.Data.Sqlite;

namespace Mochi.Core.Data;

public sealed class ProviderStore(MochiDb db)
{
    public ProviderProfile Add(string name, ProviderKind kind, string baseUrl, string model, string apiKey, bool hostedSearch = false, string? extraJson = null)
    {
        var now = SessionStore.NowMs();
        var profile = new ProviderProfile
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = name.Trim(),
            Kind = kind,
            BaseUrl = baseUrl.Trim(),
            Model = model.Trim(),
            ApiKeyProtected = SecretProtector.Protect(apiKey),
            ExtraJson = extraJson,
            HostedSearch = hostedSearch,
            CreatedAt = now,
            UpdatedAt = now,
        };

        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO provider_profiles (Id, Name, Kind, BaseUrl, ApiKeyProtected, Model, ExtraJson, HostedSearch, CreatedAt, UpdatedAt) VALUES ($id, $name, $kind, $base, $key, $model, $extra, $hosted, $created, $updated)";
        command.Parameters.AddWithValue("$id", profile.Id);
        command.Parameters.AddWithValue("$name", profile.Name);
        command.Parameters.AddWithValue("$kind", profile.Kind.ToString());
        command.Parameters.AddWithValue("$base", profile.BaseUrl);
        command.Parameters.AddWithValue("$key", profile.ApiKeyProtected);
        command.Parameters.AddWithValue("$model", profile.Model);
        command.Parameters.AddWithValue("$extra", (object?)profile.ExtraJson ?? DBNull.Value);
        command.Parameters.AddWithValue("$hosted", profile.HostedSearch ? 1 : 0);
        command.Parameters.AddWithValue("$created", profile.CreatedAt);
        command.Parameters.AddWithValue("$updated", profile.UpdatedAt);
        command.ExecuteNonQuery();
        return profile;
    }

    public void Update(ProviderProfile profile, string? apiKey = null)
    {
        if (apiKey is not null)
        {
            profile.ApiKeyProtected = SecretProtector.Protect(apiKey);
        }

        profile.UpdatedAt = SessionStore.NowMs();
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE provider_profiles SET Name = $name, Kind = $kind, BaseUrl = $base, ApiKeyProtected = $key, Model = $model, ExtraJson = $extra, HostedSearch = $hosted, UpdatedAt = $updated WHERE Id = $id";
        command.Parameters.AddWithValue("$name", profile.Name);
        command.Parameters.AddWithValue("$kind", profile.Kind.ToString());
        command.Parameters.AddWithValue("$base", profile.BaseUrl);
        command.Parameters.AddWithValue("$key", profile.ApiKeyProtected);
        command.Parameters.AddWithValue("$model", profile.Model);
        command.Parameters.AddWithValue("$extra", (object?)profile.ExtraJson ?? DBNull.Value);
        command.Parameters.AddWithValue("$hosted", profile.HostedSearch ? 1 : 0);
        command.Parameters.AddWithValue("$updated", profile.UpdatedAt);
        command.Parameters.AddWithValue("$id", profile.Id);
        command.ExecuteNonQuery();
    }

    public void Delete(string id)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM provider_profiles WHERE Id = $id";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    public List<ProviderProfile> List()
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Name, Kind, BaseUrl, ApiKeyProtected, Model, ExtraJson, HostedSearch, CreatedAt, UpdatedAt FROM provider_profiles ORDER BY CreatedAt";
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
        command.CommandText = "SELECT Id, Name, Kind, BaseUrl, ApiKeyProtected, Model, ExtraJson, HostedSearch, CreatedAt, UpdatedAt FROM provider_profiles WHERE Id = $id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public string GetApiKey(string id)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT ApiKeyProtected FROM provider_profiles WHERE Id = $id";
        command.Parameters.AddWithValue("$id", id);
        var value = command.ExecuteScalar();
        return value is string protectedKey ? SecretProtector.Unprotect(protectedKey) : "";
    }

    private static ProviderProfile Map(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(0),
        Name = reader.GetString(1),
        Kind = Enum.Parse<ProviderKind>(reader.GetString(2)),
        BaseUrl = reader.GetString(3),
        ApiKeyProtected = reader.GetString(4),
        Model = reader.GetString(5),
        ExtraJson = reader.IsDBNull(6) ? null : reader.GetString(6),
        HostedSearch = reader.GetInt64(7) != 0,
        CreatedAt = reader.GetInt64(8),
        UpdatedAt = reader.GetInt64(9),
    };
}
