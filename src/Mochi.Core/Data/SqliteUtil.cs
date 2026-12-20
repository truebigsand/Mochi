namespace Mochi.Core.Data;

internal static class SqliteUtil
{
    public static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public static string LikePattern(string query)
        => "%" + query.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

    public static T ParseEnum<T>(string raw, T fallback) where T : struct, Enum
        => Enum.TryParse<T>(raw, ignoreCase: true, out var value) ? value : fallback;
}
