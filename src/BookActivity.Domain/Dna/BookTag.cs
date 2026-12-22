using System;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace BookActivity.Domain.Dna;

public sealed class BookTag
{
    public const int MaxLength = 48;
    public const int Limit = 7;

    public string Key
    {
        get; private init;
    }
    public string Name
    {
        get; private init;
    }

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
        return new BookTag { Key = name.ToLowerInvariant().Replace('ё', 'е'), Name = name };
    }
}
