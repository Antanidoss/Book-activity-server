using BookActivity.Domain.Interfaces;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Dna;

internal sealed class DnaFeedbackHandler(IDbContext db) : IRequestHandler<SaveDnaFeedback, ValidationResult>
{
    public async Task<ValidationResult> Handle(SaveDnaFeedback request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.AcquireLockAsync($"reader-create:{request.UserId}:{request.BookId}", ct);
        var book = await db.Finished(request.UserId).SingleOrDefaultAsync(b => b.BookId == request.BookId, ct);
        if (book == null)
        {
            return new ValidationResult([new ValidationFailure(nameof(request.BookId), "Book not finished.")]);
        }

        var impression = await db.BookImpressions.SingleOrDefaultAsync(i => i.ActiveBookId == book.Id, ct);
        if (impression == null)
        {
            impression = new BookImpression { ActiveBookId = book.Id };
            db.BookImpressions.Add(impression);
        }

        impression.Liked = request.Input.Liked;
        impression.Pace = request.Input.Pace;
        impression.Mood = request.Input.Mood;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new ValidationResult();
    }
}
