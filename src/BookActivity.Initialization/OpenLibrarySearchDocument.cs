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
    public OpenLibraryBook? ToBook() => ToBook(null);

    public OpenLibraryBook? ToBook(string? editionKey)
    {
        var edition = Editions?.Docs?.FirstOrDefault(e => e?.Language?.Contains("rus") == true
            && (editionKey == null || e.Key == editionKey)
            && e.Title is { Length: <= Book.MaxTitleLength } && !e.Title.Contains('\0')
            && e.Title.Any(c => c is >= '\u0400' and <= '\u052f') && ValidKey(e.Key, @"/books/OL[0-9]+M"));
        if (edition == null || !ValidKey(Key, @"/works/OL[0-9]+W"))
            return null;

        return new(Key, edition.Key, edition.Title.Trim(), edition.CoverId is > 0 ? edition.CoverId : null, ReadAuthors())
        {
            Categories = OpenLibraryGenres.Match(Subjects),
            Isbn = edition.Isbn?.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value) && IsbnValidation.IsValid(value))?.Trim()
        };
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
