using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Models;
using BookActivity.Domain.Specifications.BookSpecs;
using BookActivity.Infrastructure.Data.EF;
using MediatR;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

internal sealed record SearchWantedBooks(Guid UserId, bool IncludePrivate) : IRequest<IQueryable<Book>>;
