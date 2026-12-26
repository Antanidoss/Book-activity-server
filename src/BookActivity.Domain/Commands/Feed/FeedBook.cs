using System;

namespace BookActivity.Domain.Commands.Feed;

public sealed record FeedBook(Guid Id, string Title, string CoverUrl, int? OpenLibraryCoverId);
