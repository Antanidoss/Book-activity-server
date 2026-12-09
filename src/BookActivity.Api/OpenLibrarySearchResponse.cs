using BookActivity.Initialization;

namespace BookActivity.Api;

internal sealed record OpenLibrarySearchResponse(int? Start, int? NumFound, OpenLibrarySearchDocument[] Docs);
