using System;
using BookActivity.Domain.Commands.Feed;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

public sealed record ProfileShelf(Guid Id, string Name, bool IsPublic, int Count, FeedBook[] Books);
