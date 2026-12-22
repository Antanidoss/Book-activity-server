using MediatR;
using System;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

internal sealed record GetLibraryPicks(Guid? UserId) : IRequest<LibrarySection[]>;
