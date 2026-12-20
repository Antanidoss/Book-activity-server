using System.Linq;
using BookActivity.Domain.Models;
using MediatR;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

internal sealed record SearchUsers(string Name, string CompletedBook) : IRequest<IQueryable<AppUser>>;
