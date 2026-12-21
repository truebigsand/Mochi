using Microsoft.Data.Sqlite;

namespace Mochi.Core.Storage;

public static class SqliteUtil
{
    public static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public static string? NormalizeOptional(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static string LikePattern(string query)
    {
        var escaped = query
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
        return $"%{escaped}%";
    }

    public static T ParseEnum<T>(string? raw, T fallback) where T : struct, Enum
        => Enum.TryParse<T>(raw, ignoreCase: true, out var value) ? value : fallback;

    public static bool TryParseLocalDay(string? text, out DateTime date)
        => DateTime.TryParseExact(
            (text ?? "").Trim(),
            "yyyy-MM-dd",
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None,
            out date);

    public static long StartOfLocalDayMs(DateTime localDate)
    {
        var tz = TimeZoneInfo.Local;
        var start = new DateTime(localDate.Year, localDate.Month, localDate.Day, 0, 0, 0, 0, DateTimeKind.Unspecified);
        var limit = start.AddDays(1);
        while (tz.IsInvalidTime(start) && start < limit)
        {
            start = start.AddMinutes(1);
        }

        var offset = tz.IsAmbiguousTime(start)
            ? tz.GetAmbiguousTimeOffsets(start).Max()
            : tz.GetUtcOffset(start);
        return new DateTimeOffset(start, offset).ToUnixTimeMilliseconds();
    }

    public static long EndOfLocalDayMs(DateTime localDate)
    {
        var tz = TimeZoneInfo.Local;
        var start = new DateTime(localDate.Year, localDate.Month, localDate.Day, 0, 0, 0, 0, DateTimeKind.Unspecified);
        var end = new DateTime(localDate.Year, localDate.Month, localDate.Day, 23, 59, 59, 999, DateTimeKind.Unspecified);
        while (tz.IsInvalidTime(end) && end > start)
        {
            end = end.AddMinutes(-1);
        }

        var offset = tz.IsAmbiguousTime(end)
            ? tz.GetAmbiguousTimeOffsets(end).Min()
            : tz.GetUtcOffset(end);
        return new DateTimeOffset(end, offset).ToUnixTimeMilliseconds();
    }
}

public static class SqliteExecutor
{
    public static List<T> QueryList<T>(
        Database db,
        string sql,
        Action<SqliteCommand>? bind,
        Func<SqliteDataReader, T> map)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        bind?.Invoke(command);
        using var reader = command.ExecuteReader();
        var list = new List<T>();
        while (reader.Read())
        {
            list.Add(map(reader));
        }

        return list;
    }

    public static T? QuerySingle<T>(
        Database db,
        string sql,
        Action<SqliteCommand>? bind,
        Func<SqliteDataReader, T> map)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        bind?.Invoke(command);
        using var reader = command.ExecuteReader();
        return reader.Read() ? map(reader) : default;
    }

    public static int Execute(Database db, string sql, Action<SqliteCommand>? bind = null)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        bind?.Invoke(command);
        return command.ExecuteNonQuery();
    }

    public static T InTransaction<T>(Database db, Func<SqliteConnection, SqliteTransaction, T> work)
    {
        using var connection = db.Open();
        using var transaction = connection.BeginTransaction();
        var result = work(connection, transaction);
        transaction.Commit();
        return result;
    }

    public static void InTransaction(Database db, Action<SqliteConnection, SqliteTransaction> work)
        => InTransaction(db, (conn, tx) =>
        {
            work(conn, tx);
            return 0;
        });
}
