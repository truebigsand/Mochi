using System.Globalization;
using System.Text.RegularExpressions;

namespace Mochi.App.Features.Daily;

public sealed record ParsedTodoInput(string Title, DateTime? DueDate, IReadOnlyList<string> Tags)
{
    public bool HasHints => DueDate is not null || Tags.Count > 0;
}

public static class TodoQuickParser
{
    private static readonly Regex TagRegex = new(@"(?:^|\s)#([^\s#,，;；]+)", RegexOptions.Compiled, TimeSpan.FromMilliseconds(200));
    private static readonly Regex IsoDateRegex = new(@"(?<!\d)(\d{4}-\d{1,2}-\d{1,2})(?!\d)", RegexOptions.Compiled, TimeSpan.FromMilliseconds(200));
    private static readonly Regex ShortDateRegex = new(@"(?<!\d)(\d{1,2})-(\d{1,2})(?!\d)", RegexOptions.Compiled, TimeSpan.FromMilliseconds(200));
    private static readonly Regex RelativeRegex = new(@"(下下周|下周|本周|这周|周|星期)([一二三四五六日天])?", RegexOptions.Compiled, TimeSpan.FromMilliseconds(200));
    private static readonly Regex DayWordRegex = new(@"(今天|今日|明天|明日|后天)", RegexOptions.Compiled, TimeSpan.FromMilliseconds(200));

    public static ParsedTodoInput Parse(string rawInput, DateTime? todayOverride = null)
    {
        var today = (todayOverride ?? DateTime.Today).Date;
        var text = (rawInput ?? "").Trim();
        if (text.Length == 0)
        {
            return new ParsedTodoInput("", null, []);
        }

        var tags = new List<string>();
        text = TagRegex.Replace(text, match =>
        {
            var tag = match.Groups[1].Value.Trim();
            if (tag.Length > 0 && !tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
            {
                tags.Add(tag);
            }

            return " ";
        });

        DateTime? dueDate = null;

        var isoMatch = IsoDateRegex.Match(text);
        if (isoMatch.Success && DateTime.TryParseExact(
                isoMatch.Groups[1].Value,
                ["yyyy-M-d", "yyyy-MM-dd"],
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var isoDate))
        {
            dueDate = isoDate.Date;
            text = RemoveRange(text, isoMatch.Index, isoMatch.Length);
        }

        if (dueDate is null)
        {
            var dayMatch = DayWordRegex.Match(text);
            if (dayMatch.Success)
            {
                dueDate = dayMatch.Value switch
                {
                    "今天" or "今日" => today,
                    "明天" or "明日" => today.AddDays(1),
                    "后天" => today.AddDays(2),
                    _ => null,
                };
                if (dueDate is not null)
                {
                    text = RemoveRange(text, dayMatch.Index, dayMatch.Length);
                }
            }
        }

        if (dueDate is null)
        {
            var relMatch = RelativeRegex.Match(text);
            if (relMatch.Success)
            {
                var prefix = relMatch.Groups[1].Value;
                var dayChar = relMatch.Groups[2].Value;
                if (dayChar.Length > 0)
                {
                    var targetDow = ParseWeekday(dayChar[0]);
                    var deltaToMonday = ((int)today.DayOfWeek + 6) % 7;
                    var thisMonday = today.AddDays(-deltaToMonday);
                    var offsetFromMonday = ((int)targetDow + 6) % 7;
                    dueDate = prefix switch
                    {
                        "下下周" => thisMonday.AddDays(14 + offsetFromMonday),
                        "下周" => thisMonday.AddDays(7 + offsetFromMonday),
                        "本周" or "这周" => thisMonday.AddDays(offsetFromMonday),
                        _ => NextOrSameWeekday(today, targetDow),
                    };
                    text = RemoveRange(text, relMatch.Index, relMatch.Length);
                }
                else if (prefix == "下周")
                {
                    dueDate = today.AddDays(7);
                    text = RemoveRange(text, relMatch.Index, relMatch.Length);
                }
                else if (prefix == "下下周")
                {
                    dueDate = today.AddDays(14);
                    text = RemoveRange(text, relMatch.Index, relMatch.Length);
                }
            }
        }

        if (dueDate is null)
        {
            var shortMatch = ShortDateRegex.Match(text);
            if (shortMatch.Success
                && int.TryParse(shortMatch.Groups[1].Value, out var month)
                && int.TryParse(shortMatch.Groups[2].Value, out var day)
                && month is >= 1 and <= 12
                && day >= 1 && day <= DateTime.DaysInMonth(today.Year, month))
            {
                var candidate = new DateTime(today.Year, month, day);
                if (candidate < today)
                {
                    candidate = day <= DateTime.DaysInMonth(today.Year + 1, month)
                        ? new DateTime(today.Year + 1, month, day)
                        : candidate;
                }

                dueDate = candidate;
                text = RemoveRange(text, shortMatch.Index, shortMatch.Length);
            }
        }

        var cleaned = Regex.Replace(text, @"\s{2,}", " ").Trim();
        return new ParsedTodoInput(cleaned.Length > 0 ? cleaned : (rawInput ?? "").Trim(), dueDate, tags);
    }

    private static string RemoveRange(string input, int index, int length)
        => (input[..index] + " " + input[(index + length)..]).Trim();

    private static DayOfWeek ParseWeekday(char ch) => ch switch
    {
        '一' => DayOfWeek.Monday,
        '二' => DayOfWeek.Tuesday,
        '三' => DayOfWeek.Wednesday,
        '四' => DayOfWeek.Thursday,
        '五' => DayOfWeek.Friday,
        '六' => DayOfWeek.Saturday,
        _ => DayOfWeek.Sunday,
    };

    private static DateTime NextOrSameWeekday(DateTime today, DayOfWeek target)
    {
        var diff = ((int)target - (int)today.DayOfWeek + 7) % 7;
        return today.AddDays(diff);
    }
}
