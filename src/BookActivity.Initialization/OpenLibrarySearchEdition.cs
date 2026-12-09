using System.Text.Json.Serialization;

namespace BookActivity.Initialization;

public sealed record OpenLibrarySearchEdition(string Key, string Title, string[]? Language,
    [property: JsonPropertyName("cover_i")] int? CoverId, string[]? Isbn = null);
