using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace BookActivity.Domain.Dna;

public sealed class BookTag
{
    public const int MaxLength = 48;
    public const int Limit = 7;

    public static readonly IReadOnlyDictionary<string, BookTag> Formats = new Dictionary<string, BookTag>
    {
        ["dialogues"] = Parse("Примеры диалогов"),
        ["work"] = Parse("Для работы"),
        ["exercises"] = Parse("Упражнения"),
        ["cases"] = Parse("Разбор кейсов"),
        ["checklists"] = Parse("Чек-листы"),
        ["diagrams"] = Parse("Схемы")
    };

    public string Key
    {
        get; private init;
    }

    public string Name
    {
        get; private init;
    }

    public static string FormatKey(string tagKey) => Formats.FirstOrDefault(pair => pair.Value.Key == tagKey).Key;

    public static bool IsVisible(string key) => key is not ("прикладная" or "для начинающих");

    public static BookTag Parse(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > MaxLength || value.Any(char.IsControl))
        {
            return null;
        }

        var name = Regex.Replace(value.Normalize(NormalizationForm.FormKC).Trim(), @"\s+", " ")
            .Replace('–', '-').Replace('‑', '-').Replace('‐', '-');
        if (name.Length > MaxLength || !name.Any(char.IsLetter) ||
            !Regex.IsMatch(name, @"^\.?[\p{L}\d][\p{L}\d +#&'-]*$"))
        {
            return null;
        }

        name = name.ToLowerInvariant() switch
        {
            "хоррор" or "ужасы" or "horror" or "horror fiction" => "Хоррор",
            "маркетинг" or "marketing" => "Маркетинг",
            "программирование" or "programming" => "Программирование",
            "стартап" or "стартапы" or "startup" or "startups" => "Стартапы",
            "customer development" or "custdev" or "кастдев" => "Customer Development",
            _ => char.ToUpperInvariant(name[0]) + name[1..]
        };
        var key = name.ToLowerInvariant().Replace('ё', 'е');
        return IsVisible(key) ? new BookTag { Key = key, Name = name } : null;
    }
}
