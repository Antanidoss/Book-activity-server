using System;
using System.Linq;
using BookActivity.Domain.Models;
using MediatR;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

internal sealed record SearchFollowUsers(Guid UserId, bool Followers) : IRequest<IQueryable<AppUser>>;
