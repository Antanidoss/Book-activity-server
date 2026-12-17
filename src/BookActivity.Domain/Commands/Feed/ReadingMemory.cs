using System;

namespace BookActivity.Domain.Commands.Feed;

public sealed record ReadingMemory(
    Guid UserId, DateOnly Day, DateOnly NoteDate, bool IsAnniversary, bool IsQuote,
    string Text, FeedBook Book, string[] Authors);
