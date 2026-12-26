using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.BookOpinionCommads;

internal sealed class BookOpinionAuthorHandler(IDbContext db) :
    IRequestHandler<EditBookOpinion, ValidationResult>,
    IRequestHandler<DeleteBookOpinion, ValidationResult>
{
    public async Task<ValidationResult> Handle(EditBookOpinion request, CancellationToken cancellationToken)
    {
        var description = BookOpinion.NormalizeDescription(request.Description);
        var updated = await OwnReview(request.Id, request.UserId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(o => o.Description, description)
                .SetProperty(o => o.Grade, request.Grade.Value)
                .SetProperty(o => o.TimeOfUpdate, DateTime.UtcNow), cancellationToken);

        return Result(updated);
    }

    public async Task<ValidationResult> Handle(DeleteBookOpinion request, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.AcquireLockAsync(BookOpinion.LockKey(request.Id), cancellationToken);
        var deleted = await OwnReview(request.Id, request.UserId).ExecuteDeleteAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        return Result(deleted);
    }

    private IQueryable<BookOpinion> OwnReview(Guid id, Guid userId) =>
        db.BookOpinions.Where(o => o.Id == id && userId != Guid.Empty && o.UserId == userId);

    private static ValidationResult Result(int affected) => affected == 1
        ? new()
        : new([new ValidationFailure("Id", "Review unavailable.") { ErrorCode = BookOpinion.UnavailableCode }]);
}
