using System;

namespace BookActivity.Domain.Commands.Feed;

public sealed record ReadingMemory(
    Guid UserId, DateOnly Day, DateOnly NoteDate, bool IsAnniversary, string Text, FeedBook Book, string[] Authors);
