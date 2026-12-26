using BookActivity.Initialization;

namespace BookActivity.Api;

internal sealed record OpenLibrarySearchPage(OpenLibraryBook[] Books, bool HasMore, DateTime? Head = null,
    DateTime[] Created = null);
