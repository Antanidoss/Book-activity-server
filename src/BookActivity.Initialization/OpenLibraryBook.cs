using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using BookActivity.Domain.Models;

namespace BookActivity.Initialization;

public sealed record OpenLibraryBook(string WorkKey, string EditionKey, string Title, int? CoverId,
    IReadOnlyList<Author> Authors)
{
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

public sealed record OpenLibrarySearchDocument(
    string Key,
    [property: JsonPropertyName("author_key")] string[]? AuthorKeys,
    [property: JsonPropertyName("author_name")] string[]? AuthorNames,
    OpenLibraryEditions? Editions)
{
    public OpenLibraryBook? ToBook()
    {
        var edition = Editions?.Docs?.FirstOrDefault(e => e?.Language?.Contains("rus") == true
            && e.Title is { Length: <= Book.MaxTitleLength } && !e.Title.Contains('\0')
            && e.Title.Any(c => c is >= '\u0400' and <= '\u052f') && ValidKey(e.Key, @"/books/OL[0-9]+M"));
        if (edition == null || !ValidKey(Key, @"/works/OL[0-9]+W"))
            return null;

        return new(Key, edition.Key, edition.Title.Trim(), edition.CoverId is > 0 ? edition.CoverId : null, ReadAuthors());
    }

    private List<Author> ReadAuthors()
    {
        var result = new List<Author>();
        if (AuthorKeys == null || AuthorNames == null || AuthorKeys.Length != AuthorNames.Length)
            return result;

        foreach (var (key, name) in AuthorKeys.Zip(AuthorNames))
        {
            var authorKey = "/authors/" + key;
            var fullName = name?.Trim();
            var separator = fullName?.LastIndexOf(' ') ?? -1;
            if (!ValidKey(authorKey, @"/authors/OL[0-9]+A") || separator <= 0 || fullName!.Contains('\0'))
                return [];

            var firstName = fullName[..separator].TrimEnd();
            var surname = fullName[(separator + 1)..];
            if (firstName.Length > Author.MaxNameLength || surname.Length > Author.MaxNameLength)
                return [];

            result.Add(new Author(firstName, surname) { OpenLibraryAuthorKey = authorKey });
        }

        return result;
    }

    private static bool ValidKey(string? key, string pattern) =>
        key is { Length: <= OpenLibraryRecord.MaxKeyLength } && Regex.IsMatch(key, @"\A" + pattern + @"\z");
}

public sealed record OpenLibraryEditions(OpenLibrarySearchEdition[]? Docs);

public sealed record OpenLibrarySearchEdition(string Key, string Title, string[]? Language,
    [property: JsonPropertyName("cover_i")] int? CoverId);
