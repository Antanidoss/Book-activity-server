using MediatR;
using System;

namespace BookActivity.Domain.Queries.AppUserQueries;

public sealed record GetLinkableProvidersQuery(Guid UserId, string[] EnabledProviders) : IRequest<string[]>;
