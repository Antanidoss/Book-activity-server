using BookActivity.Initialization;

namespace BookActivity.Api;

internal sealed record OpenLibrarySearchPage(int NumFound, OpenLibraryBook[] Books);
