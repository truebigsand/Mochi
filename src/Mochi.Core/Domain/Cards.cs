using System.Text.Json;

namespace Mochi.Core.Domain;

public sealed class CardOption
{
    public string Label { get; set; } = "";
    public string? Description { get; set; }
}

public sealed class CardQuestion
{
    public string? Id { get; set; }
    public string? Question { get; set; }
    public string Type { get; set; } = "single";
    public List<CardOption>? Options { get; set; }
    public bool Required { get; set; } = true;
}

public sealed class CardSpec
{
    public string Title { get; set; } = "";
    public List<CardQuestion> Questions { get; set; } = [];
}

public sealed class CardAnswer
{
    public string Id { get; set; } = "";
    public string Question { get; set; } = "";
    public string Type { get; set; } = "";
    public List<string> Values { get; set; } = [];
}

public static class CardSpecCodec
{
    internal static readonly JsonSerializerOptions Options = JsonDefaults.Options;

    public static CardSpec Normalize(string? title, IEnumerable<CardQuestion>? questions)
    {
        if (questions is null)
        {
            throw new ArgumentException("至少需要一个问题。");
        }

        var normalizedQuestions = new List<CardQuestion>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in questions)
        {
            if (normalizedQuestions.Count >= 10)
            {
                throw new ArgumentException("一张卡片最多 10 个问题。");
            }

            if (raw is null)
            {
                continue;
            }

            var type = NormalizeType(raw.Type);
            var questionText = Trim(raw.Question, 200);
            if (questionText.Length == 0)
            {
                throw new ArgumentException("问题文本不能为空。");
            }

            var id = string.IsNullOrWhiteSpace(raw.Id) ? "q" + (normalizedQuestions.Count + 1) : raw.Id.Trim();
            var uniqueId = id;
            var suffix = 2;
            while (!ids.Add(uniqueId))
            {
                uniqueId = id + "_" + suffix;
                suffix++;
            }

            normalizedQuestions.Add(new CardQuestion
            {
                Id = uniqueId,
                Question = questionText,
                Type = type,
                Options = NormalizeOptions(raw.Options, type),
                Required = raw.Required,
            });
        }

        if (normalizedQuestions.Count == 0)
        {
            throw new ArgumentException("至少需要一个问题。");
        }

        var normalizedTitle = Trim(title, 80);
        return new CardSpec
        {
            Title = normalizedTitle.Length == 0 ? "请确认" : normalizedTitle,
            Questions = normalizedQuestions,
        };
    }

    public static string Serialize(CardSpec spec) => JsonSerializer.Serialize(spec, Options);

    public static CardSpec? TryParse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var spec = JsonSerializer.Deserialize<CardSpec>(json, Options);
            return spec is null ? null : Normalize(spec.Title, spec.Questions);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            return null;
        }
    }

    public static string SerializeAnswers(IEnumerable<CardAnswer> answers)
        => JsonSerializer.Serialize(new { answers = answers.ToList() }, Options);

    public static List<CardAnswer> TryParseAnswers(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("answers", out var answers) || answers.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            var raw = answers.Deserialize<List<CardAnswer>>(Options) ?? [];
            return raw
                .Where(item => item is not null)
                .Select(item => new CardAnswer
                {
                    Id = item.Id ?? "",
                    Question = item.Question ?? "",
                    Type = item.Type ?? "",
                    Values = item.Values ?? [],
                })
                .ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string NormalizeType(string? type)
    {
        var normalized = (type ?? "").Trim().ToLowerInvariant();
        return normalized switch
        {
            "" or "single" or "radio" or "single_choice" => "single",
            "multi" or "multiple" or "checkbox" or "multi_choice" => "multi",
            "confirm" or "confirmation" or "yesno" or "yes_no" => "confirm",
            _ => throw new ArgumentException($"未知的问题类型：{type}，可用 single、multi、confirm。"),
        };
    }

    private static List<CardOption> NormalizeOptions(List<CardOption>? rawOptions, string type)
    {
        var options = new List<CardOption>();
        var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in rawOptions ?? [])
        {
            if (raw is null)
            {
                continue;
            }

            var label = Trim(raw.Label, 80);
            if (label.Length == 0 || !labels.Add(label))
            {
                continue;
            }

            var description = Trim(raw.Description, 160);
            options.Add(new CardOption { Label = label, Description = description.Length == 0 ? null : description });
            if (options.Count >= 20)
            {
                break;
            }
        }

        if (type == "confirm")
        {
            return options.Count < 2
                ? [new CardOption { Label = "确认" }, new CardOption { Label = "取消" }]
                : options.Take(2).ToList();
        }

        if (options.Count < 2)
        {
            throw new ArgumentException("单选或多选问题至少需要两个不同选项。");
        }

        return options;
    }

    private static string Trim(string? value, int maxLength)
    {
        var trimmed = (value ?? "").Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}
