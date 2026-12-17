using System;
using BookActivity.Domain.Commands.Feed;
using MediatR;

namespace BookActivity.Domain.Commands.Shelves;

public sealed record ListShelfBooks(Guid UserId, Guid ShelfId, int Skip) : IRequest<FeedBook[]>;
