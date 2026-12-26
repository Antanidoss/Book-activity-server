using MediatR;
using System;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

internal sealed record GetLibraryPage(Guid UserId, Guid? ShelfId, bool WithFullRead, bool? Completed, string Title,
    LibraryPageSort Sort, int Skip, int Take) : IRequest<LibraryPage>;
