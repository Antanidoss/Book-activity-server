using System.Text.Json;
using BookActivity.Initialization;

namespace BookActivity.Api;

internal sealed record OpenLibraryWork(string[] AuthorKeys, string[] Subjects, string Description)
{
    internal static OpenLibraryWork Read(JsonElement row)
    {
        var authors = row.Items("authors").Select(role => role.Field("author").Text("key") ?? role.Text("key"))
            .ToArray();
        return authors.Length > 0 && authors.All(OpenLibrarySearchDocument.ValidAuthorKey)
            ? new(authors, row.Strings("subjects"), row.DescriptionText())
            : null;
    }
}
