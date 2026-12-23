namespace BookActivity.Infrastructure.Data.Graphql.Queries;

public enum ReaderSectionKind
{
    Similar,
    Together,
    Discover,
    Circle
}

public sealed record ReaderSection(ReaderSectionKind Kind, ReaderPick[] Items);
