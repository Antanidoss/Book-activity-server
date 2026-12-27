using MediatR;
using System;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

internal sealed record GetReaderPicks(Guid UserId, bool IncludeCategories = true, bool IncludeBookDetails = true)
    : IRequest<ReaderSection[]>;
