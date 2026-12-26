using System.Linq;
using BookActivity.Domain.Models;
using MediatR;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

public enum CatalogBookSort
{
    Newest,
    Oldest,
    Popular
}

internal sealed record SearchBooks(
    float MinimumRating, float MaximumRating, CatalogBookSort? Sort, string Search, string[] Tags)
    : IRequest<IQueryable<Book>>;
