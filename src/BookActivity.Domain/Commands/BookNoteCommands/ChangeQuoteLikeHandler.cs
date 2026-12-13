using BookActivity.Domain.Achievements;
using System;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Events.NotificationsEvents;
using System.Linq;
using BookActivity.Domain.Models;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.BookNoteCommands;

internal sealed class ChangeQuoteLikeHandler(IDbContext db) : IRequestHandler<ChangeQuoteLike, ValidationResult>
{
    public async Task<ValidationResult> Handle(ChangeQuoteLike request, CancellationToken cancellationToken)
    {
        var validation = new ChangeQuoteLikeValidation().Validate(request);
        if (!validation.IsValid)
            return validation;

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.AcquireLockAsync($"quote-like:{request.QuoteId}:{request.UserId}", cancellationToken);
        if (!await db.BookNotes.AnyAsync(n => n.Id == request.QuoteId && n.IsQuote, cancellationToken))
            return new(new[] { new ValidationFailure("", "Quote not found.") });

        var like = await db.BookNoteLikes.FirstOrDefaultAsync(
            l => l.BookNoteId == request.QuoteId && l.UserIdWhoLike == request.UserId, cancellationToken);
        if (request.Add && like == null)
        {
            db.BookNoteLikes.Add(new BookNoteLike(request.QuoteId, request.UserId));
            var owner = await db.BookNotes.Where(n => n.Id == request.QuoteId)
                .Select(n => n.ActiveBook.UserId).SingleAsync(cancellationToken);
            await SocialNotifications.AddAsync(db, request.UserId, new[] { (owner, "quoteLike") }, null, null, null, cancellationToken);
            await AchievementAwards.SaveActivityAsync(db, request.UserId, AchievementCatalog.LikedQuotes, cancellationToken);
        }
        else if (!request.Add && like != null)
        {
            db.BookNoteLikes.Remove(like);
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new();
    }
}
