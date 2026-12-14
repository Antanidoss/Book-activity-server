using BookActivity.Domain.Models;
using MediatR;

namespace BookActivity.Domain.Commands.BookRequests;

public sealed record PendingBookRequests(int Skip) : IRequest<BookRequest[]>
{
    public const int PageSize = 20;
}
