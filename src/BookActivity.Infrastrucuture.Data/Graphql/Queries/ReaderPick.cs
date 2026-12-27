using BookActivity.Domain.Models;
using System;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

public sealed record ReaderPick(AppUser Reader, ReaderPickBook[] Books, int? Match = null, int CommonCount = 0,
    int SimilarRatings = 0, int MutualCount = 0, string SharedCategory = null, int? Progress = null,
    int? MyProgress = null)
{
    public Guid ReaderId => Reader.Id;
}
