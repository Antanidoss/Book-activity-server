using BookActivity.Domain.Commands.Feed;

namespace BookActivity.Api.Controllers;

public sealed record FeedInput(bool Seen, ViewInput[] Exclude, Guid? SessionId, DateTime? Before);
