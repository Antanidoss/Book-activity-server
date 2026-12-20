using System.Collections.Generic;
using MediatR;

namespace BookActivity.Infrastructure.Data.Graphql;

internal sealed record GetBookSummaries(IReadOnlyList<BookSummaryKey> Keys)
    : IRequest<IReadOnlyDictionary<BookSummaryKey, BookSummary>>;
