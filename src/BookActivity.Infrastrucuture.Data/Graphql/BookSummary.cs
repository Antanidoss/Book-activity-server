namespace BookActivity.Infrastructure.Data.Graphql;

public sealed record BookSummary(float Rating, int Opinions, bool IsActive, bool HasOpinion, bool IsWanted);
