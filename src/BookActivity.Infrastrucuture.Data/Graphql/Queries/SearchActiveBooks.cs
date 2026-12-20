using System;
using System.Linq;
using BookActivity.Domain.Models;
using MediatR;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

internal sealed record SearchActiveBooks(Guid UserId, bool WithFullRead,
    bool? Completed) : IRequest<IQueryable<ActiveBook>>;
