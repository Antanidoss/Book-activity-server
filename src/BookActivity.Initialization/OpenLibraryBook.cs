using System.Text.RegularExpressions;
using BookActivity.Domain.Models;

namespace BookActivity.Initialization;

public sealed record OpenLibraryBook(string WorkKey, string EditionKey, string Title, int? CoverId,
    IReadOnlyList<Author> Authors)
{
    public string? Isbn
    {
        get; init;
    }

    public IReadOnlyList<string> Categories { get; init; } = [];

    public static bool HasRussianDescription(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > Book.MaxDescriptionLength || text.Contains('\0'))
            return false;

        var russianLetters = 0;
        var otherLetters = 0;
        // Open Library descriptions can contain long links to related works in any language.
        var prose = Regex.Replace(text, @"https?://[^\s)\]]+", string.Empty, RegexOptions.IgnoreCase);
        foreach (var letter in prose)
        {
            if (letter is >= 'А' and <= 'я' or 'Ё' or 'ё')
                russianLetters++;
            else if (char.IsLetter(letter))
            {
                if (letter is >= '\u0400' and <= '\u052f')
                    return false;
                otherLetters++;
            }
        }

        return russianLetters > otherLetters;
    }

    public string? ForeignDescription
    {
        get; set;
    }

    public string? Description
    {
        get; set;
    }
}
