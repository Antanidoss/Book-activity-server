namespace BookActivity.Infrastructure.Data.Graphql.Queries;

public sealed record LibraryPage(int TotalCount, LibraryPageItem[] Items);
