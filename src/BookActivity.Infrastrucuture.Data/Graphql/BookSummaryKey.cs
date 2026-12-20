using System;

namespace BookActivity.Infrastructure.Data.Graphql;

public readonly record struct BookSummaryKey(Guid BookId, Guid? UserId);
