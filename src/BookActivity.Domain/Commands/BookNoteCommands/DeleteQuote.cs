using System;

namespace BookActivity.Domain.Commands.BookNoteCommands;

public sealed class DeleteQuote(Guid quoteId, Guid userId) : Command
{
    public Guid QuoteId { get; } = quoteId;
    public Guid UserId { get; } = userId;
}
