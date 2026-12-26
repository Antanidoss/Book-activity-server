using System.Text.Json;
using BookActivity.Initialization;

namespace BookActivity.Api;

internal sealed record OpenLibraryEdition(string WorkKey, OpenLibrarySearchEdition Edition, string Description)
{
    internal const string Russian = "/languages/rus";

    internal static OpenLibraryEdition Read(JsonElement row)
    {
        if (!row.Items("languages").Any(language => language.Text("key") == Russian) ||
            row.Field("works") is not { ValueKind: JsonValueKind.Array } works || works.GetArrayLength() != 1)
        {
            return null;
        }

        var workKey = works[0].Text("key");
        var cover = row.Items("covers")
            .FirstOrDefault(c => c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out var id) && id > 0);
        var edition = new OpenLibrarySearchEdition(row.Text("key"), row.Text("title"), ["rus"],
            cover.ValueKind == JsonValueKind.Number ? cover.GetInt32() : null,
            [.. row.Strings("isbn_13"), .. row.Strings("isbn_10")]);
        return OpenLibrarySearchDocument.IsRussianEdition(workKey, edition)
            ? new(workKey, edition, row.DescriptionText())
            : null;
    }

    internal OpenLibraryBook ToBook(OpenLibraryWork work, IReadOnlyDictionary<string, string> names)
    {
        if (work == null)
        {
            return null;
        }

        var document = new OpenLibrarySearchDocument(WorkKey,
            work.AuthorKeys.Select(key => key["/authors/".Length..]).ToArray(),
            work.AuthorKeys.Select(key => names.GetValueOrDefault(key)).ToArray(), new([Edition]), work.Subjects);
        var book = document.ToBook();
        if (book == null || book.Authors.Count == 0)
        {
            return null;
        }

        if (OpenLibraryBook.HasRussianDescription(Description))
        {
            book.Description = Description;
        }
        else if (OpenLibraryBook.HasRussianDescription(work.Description))
        {
            book.Description = work.Description;
        }
        else
        {
            book.ForeignDescription = work.Description ?? Description;
        }

        return book;
    }
}
