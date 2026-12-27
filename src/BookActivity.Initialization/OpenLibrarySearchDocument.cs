using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using BookActivity.Domain.Models;
using BookActivity.Domain.Commands.BookCommands.Validations;

namespace BookActivity.Initialization;

public sealed record OpenLibrarySearchDocument(
    string Key,
    [property: JsonPropertyName("author_key")] string[]? AuthorKeys,
    [property: JsonPropertyName("author_name")] string[]? AuthorNames,
    OpenLibraryEditions? Editions,
    [property: JsonPropertyName("subject")] string[]? Subjects = null)
{
    public string? Title
    {
        get; init;
    }

    public OpenLibraryBook? ToBook() => ToBook(null);

    public OpenLibraryBook? ToBook(string? editionKey)
    {
        var edition = Editions?.Docs?.FirstOrDefault(e => IsRussianEdition(Key, e)
            && (editionKey == null || e!.Key == editionKey));
        if (edition == null)
            return null;

        return new(Key, edition.Key, edition.Title.Trim(), edition.CoverId is > 0 ? edition.CoverId : null, ReadAuthors())
        {
            Categories = OpenLibraryGenres.Match(Subjects),
            Isbn = edition.Isbn?.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value) && IsbnValidation.IsValid(value))?.Trim()
        };
    }

    public static bool IsRussianEdition(string workKey, OpenLibrarySearchEdition? edition) =>
        edition?.Language?.Contains("rus") == true && edition.Title != null &&
        edition.Title.AsSpan().Trim().Length <= Book.MaxTitleLength && !edition.Title.Contains('\0') &&
        edition.Title.Any(c => c is >= '\u0400' and <= '\u052f') &&
        ValidKey(edition.Key, @"/books/OL[0-9]+M") && ValidKey(workKey, @"/works/OL[0-9]+W");

    public static bool ValidAuthorKey(string key) => ValidKey(key, @"/authors/OL[0-9]+A");

    public List<Author> ReadAuthors()
    {
        var result = new List<Author>();
        if (AuthorKeys == null || AuthorNames == null || AuthorKeys.Length != AuthorNames.Length)
            return result;

        foreach (var (key, name) in AuthorKeys.Zip(AuthorNames))
        {
            var authorKey = "/authors/" + key;
            var parts = name?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (!ValidAuthorKey(authorKey) || parts is not { Length: >= 2 } || name!.Contains('\0'))
                return [];

            var firstName = string.Join(" ", parts, 0, parts.Length - 1);
            var surname = parts[^1];
            if (firstName.Length > Author.MaxNameLength || surname.Length > Author.MaxNameLength)
                return [];

            result.Add(new Author(firstName, surname) { OpenLibraryAuthorKey = authorKey });
        }

        return result;
    }

    private static bool ValidKey(string? key, string pattern) =>
        key is { Length: <= OpenLibraryRecord.MaxKeyLength } && Regex.IsMatch(key, @"\A" + pattern + @"\z");
}
