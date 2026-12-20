namespace BookActivity.Initialization;

internal sealed record SeedBook(Guid Id, string Title, string Description, string Cover, Guid[] AuthorIds,
    Guid[] CategoryIds, string? Isbn = null);
