using System;
using System.Linq;
using BookActivity.Domain.Models;
using MediatR;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

internal sealed record SearchWantedBooks(Guid UserId, bool IncludePrivate) : IRequest<IQueryable<Book>>;
