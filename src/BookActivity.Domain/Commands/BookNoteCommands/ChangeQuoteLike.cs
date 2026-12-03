using System;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.BookNoteCommands;

public sealed class ChangeQuoteLike(Guid quoteId, Guid userId, bool add) : Command
{
    public Guid QuoteId { get; } = quoteId;
    public Guid UserId { get; } = userId;
    public bool Add { get; } = add;
}

internal sealed class ChangeQuoteLikeHandler(IDbContext db) : IRequestHandler<ChangeQuoteLike, ValidationResult>
{
    public async Task<ValidationResult> Handle(ChangeQuoteLike request, CancellationToken cancellationToken)
    {
        if (request.QuoteId == Guid.Empty || request.UserId == Guid.Empty)
            return new(new[] { new ValidationFailure("", "Quote and user are required.") });

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.AcquireLockAsync($"quote-like:{request.QuoteId}:{request.UserId}", cancellationToken);
        if (!await db.BookNotes.AnyAsync(n => n.Id == request.QuoteId && n.IsQuote, cancellationToken))
            return new(new[] { new ValidationFailure("", "Quote not found.") });

        var like = await db.BookNoteLikes.FirstOrDefaultAsync(l => l.BookNoteId == request.QuoteId && l.UserIdWhoLike == request.UserId, cancellationToken);
        if (request.Add && like == null)
            db.BookNoteLikes.Add(new BookNoteLike(request.QuoteId, request.UserId));
        else if (!request.Add && like != null)
            db.BookNoteLikes.Remove(like);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new();
    }
}
