using System;

namespace BookActivity.Domain.Commands.BookNoteCommands;

public sealed class ChangeQuoteLike(Guid quoteId, Guid userId, bool add) : Command
{
    public Guid QuoteId { get; } = quoteId;
    public Guid UserId { get; } = userId;
    public bool Add { get; } = add;
}
