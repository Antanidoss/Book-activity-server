using System;
using System.Collections.Generic;
using MediatR;

namespace BookActivity.Infrastructure.Data.Graphql;

internal sealed record GetUserSummaries(IReadOnlyList<Guid> Keys, Guid? ViewerId) : IRequest<IReadOnlyDictionary<Guid,
    UserSummary>>;
