using System;
using System.Linq;
using BookActivity.Domain.Models;
using MediatR;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

public enum ReaderSort
{
    Popular,
    Trending,
    Completed,
    Reviews,
    Newest
}

internal sealed record SearchUsers(string Name, string CompletedBook, string Search, ReaderSort? Sort,
    Guid? SuggestTo)
    : IRequest<IQueryable<AppUser>>;
