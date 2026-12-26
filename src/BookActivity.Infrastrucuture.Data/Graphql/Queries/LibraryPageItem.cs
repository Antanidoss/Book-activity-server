using System;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

public sealed record LibraryPageItem(Guid? Id, double ReadingFraction, int? PaperPageCount, DateTime TimeOfUpdate,
    bool HasFile, LibraryPageBook Book);
