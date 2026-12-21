using BookActivity.Domain.Commands;
using System;

namespace BookActivity.Domain.Dna;

public sealed class SaveDnaFeedback(Guid userId, Guid bookId, DnaFeedback input) : Command
{
    public Guid UserId { get; } = userId;
    public Guid BookId { get; } = bookId;
    public DnaFeedback Input { get; } = input;
}
