using BookActivity.Domain.Achievements;
using System;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using FluentValidation.Results;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.BookOpinionCommads;

internal static class BookOpinionReaction
{
    public static async Task<ValidationResult> ChangeAsync(IDbContext db, Guid bookId, Guid authorId,
        Guid userId, Guid? opinionId, bool like, bool add, CancellationToken cancellationToken)
    {
        var validation = new BookOpinionReactionValidation().Validate((bookId, authorId, userId));
        if (!validation.IsValid)
            return validation;

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.AcquireLockAsync($"reaction:{bookId}:{authorId}:{userId}", cancellationToken);
        if (opinionId.HasValue)
        {
            await db.AcquireLockAsync(BookOpinion.LockKey(opinionId.Value), cancellationToken);
        }

        if ((add || opinionId.HasValue) && !await db.BookOpinions.AnyAsync(
            o => o.BookId == bookId && o.UserId == authorId && (!opinionId.HasValue || o.Id == opinionId),
            cancellationToken))
        {
            return new([new ValidationFailure("", "Review not found.") { ErrorCode = BookOpinion.UnavailableCode }]);
        }

        var existingLike = await db.BookOpinionLikes.FirstOrDefaultAsync(
            r => r.BookId == bookId && r.UserIdOpinion == authorId && r.UserIdWhoLike == userId, cancellationToken);
        var existingDislike = await db.BookOpinionDislikes.FirstOrDefaultAsync(
            r => r.BookId == bookId && r.UserIdOpinion == authorId && r.UserIdWhoDislike == userId, cancellationToken);

        if (like)
        {
            if (add && existingDislike != null)
                db.BookOpinionDislikes.Remove(existingDislike);
            if (add && existingLike == null)
                db.BookOpinionLikes.Add(new(bookId, authorId, userId));
            if (!add && existingLike != null)
                db.BookOpinionLikes.Remove(existingLike);
        }
        else
        {
            if (add && existingLike != null)
                db.BookOpinionLikes.Remove(existingLike);
            if (add && existingDislike == null)
                db.BookOpinionDislikes.Add(new(bookId, authorId, userId));
            if (!add && existingDislike != null)
                db.BookOpinionDislikes.Remove(existingDislike);
        }

        if (like && add && existingLike == null)
            await AchievementAwards.SaveActivityAsync(db, userId, AchievementCatalog.LikedReviews, cancellationToken);
        else
            await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new();
    }
}
