namespace Mochi.Core.Storage;

public static class SqliteUtil
{
    public static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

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

    public static long EndOfLocalDayMs(DateTime localDate)
    {
        var end = new DateTime(localDate.Year, localDate.Month, localDate.Day, 23, 59, 59, DateTimeKind.Local);
        return new DateTimeOffset(end).ToUnixTimeMilliseconds();
    }
}
