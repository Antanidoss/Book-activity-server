using BookActivity.Domain.Achievements;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Commands.BookOpinionCommads.AddBookOpinion;

internal sealed class AddBookOpinionCommandHandler(IDbContext db) : IRequestHandler<AddBookOpinionCommand,
    ValidationResult>
{
    public async Task<ValidationResult> Handle(AddBookOpinionCommand request, CancellationToken cancellationToken)
    {
        if (!request.IsValid())
            return request.ValidationResult;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.AcquireLockAsync($"opinion:{request.BookId}:{request.UserId}", cancellationToken);
        if (!await db.Books.AnyAsync(b => b.Id == request.BookId, cancellationToken))
            return new(new[] { new ValidationFailure(nameof(request.BookId), "Book not found.") });

        var description = BookOpinion.NormalizeDescription(request.Descriptions);
        var existing = await db.BookOpinions.FirstOrDefaultAsync(
            o => o.BookId == request.BookId && o.UserId == request.UserId, cancellationToken);
        if (existing != null)
            return existing.Grade == request.Grade && existing.Description == description
                ? new() : new(new[] { new ValidationFailure("", "You already reviewed this book.") });

        db.BookOpinions.Add(new(request.Grade, description, request.UserId, request.BookId));
        await AchievementAwards.SaveActivityAsync(db, request.UserId, AchievementCatalog.Reviews, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new();
    }
}
