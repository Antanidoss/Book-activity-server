using BookActivity.Domain.Models;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

public enum LibrarySectionKind
{
    Personal,
    Popular,
    Rated,
    Recent,
    Daily
}

public sealed record LibrarySection(LibrarySectionKind Kind, Book[] Items);
