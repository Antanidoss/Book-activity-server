using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Cache;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.BookOpinionCommads;

internal sealed class BookOpinionAuthorHandler(IDbContext db, CatalogCache cache) :
    IRequestHandler<EditBookOpinion, ValidationResult>,
    IRequestHandler<DeleteBookOpinion, ValidationResult>
{
    public async Task<ValidationResult> Handle(EditBookOpinion request, CancellationToken cancellationToken)
    {
        var description = BookOpinion.NormalizeDescription(request.Description);
        var review = OwnReview(request.Id, request.UserId);
        var bookId = await review.Select(o => o.BookId).SingleOrDefaultAsync(cancellationToken);
        var updated = await review
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(o => o.Description, description)
                .SetProperty(o => o.Grade, request.Grade.Value)
                .SetProperty(o => o.TimeOfUpdate, DateTime.UtcNow), cancellationToken);

        return Result(updated, bookId);
    }

    public async Task<ValidationResult> Handle(DeleteBookOpinion request, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.AcquireLockAsync(BookOpinion.LockKey(request.Id), cancellationToken);
        var review = OwnReview(request.Id, request.UserId);
        var bookId = await review.Select(o => o.BookId).SingleOrDefaultAsync(cancellationToken);
        var deleted = await review.ExecuteDeleteAsync(cancellationToken);

        if (deleted == 1)
        {
            db.InvalidateAfterCommit(CatalogPart.LibraryPage, request.UserId);
        }

        await transaction.CommitAsync(cancellationToken);

        return Result(deleted, bookId);
    }

    private IQueryable<BookOpinion> OwnReview(Guid id, Guid userId) =>
        db.BookOpinions.Where(o => o.Id == id && userId != Guid.Empty && o.UserId == userId);

    private ValidationResult Result(int affected, Guid bookId)
    {
        if (affected == 1)
        {
            cache.Remove(CatalogPart.Rating, bookId);
            cache.Remove(CatalogPart.BookCount, Guid.Empty);
            cache.Remove(CatalogPart.LibraryPicks, Guid.Empty);
            return new();
        }

        return new([new ValidationFailure("Id", "Review unavailable.") { ErrorCode = BookOpinion.UnavailableCode }]);
    }
}
