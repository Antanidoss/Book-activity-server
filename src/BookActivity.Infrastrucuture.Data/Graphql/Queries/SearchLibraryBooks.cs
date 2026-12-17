using System;
using System.Linq;
using MediatR;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

internal sealed record SearchLibraryBooks(Guid UserId, Guid? ShelfId, bool WithFullRead,
    bool? Completed) : IRequest<IQueryable<LibraryBook>>;
