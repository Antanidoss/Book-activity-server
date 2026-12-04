using System;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.BookNoteCommands;

public sealed class DeleteQuote(Guid quoteId, Guid userId) : Command
{
    public Guid QuoteId { get; } = quoteId;
    public Guid UserId { get; } = userId;
}

internal sealed class DeleteQuoteHandler(IDbContext db) : IRequestHandler<DeleteQuote, ValidationResult>
{
    public async Task<ValidationResult> Handle(DeleteQuote request, CancellationToken cancellationToken)
    {
        var quote = await db.BookNotes.Include(n => n.Likes).Include(n => n.Dislikes)
            .SingleOrDefaultAsync(n => n.Id == request.QuoteId && n.IsQuote && n.ActiveBook.UserId == request.UserId && request.UserId != Guid.Empty, cancellationToken);
        if (quote == null)
        {
            return new(new[] { new ValidationFailure("", "Quote not found.") });
        }

        db.BookNoteLikes.RemoveRange(quote.Likes);
        db.BookNoteDislikes.RemoveRange(quote.Dislikes);
        db.BookNotes.Remove(quote);
        await db.SaveChangesAsync(cancellationToken);
        return new();
    }
}
