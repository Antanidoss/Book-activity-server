using BookActivity.Domain.Interfaces;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;
using System.Collections.Generic;
using System.Linq;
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
        var input = request.Input;
        if (input.Ratings is { Count: > 0 })
        {
            var groups = await db.CurrentAnalyses().Where(a => a.BookId == book.BookId)
                .Select(a => a.StyleGroups).SingleOrDefaultAsync(ct);
            if (input.Ratings.Keys.Any(key => !ReadingStyle.Supports(groups, key)))
            {
                return new ValidationResult([new ValidationFailure(nameof(input.Ratings), "Unsupported style.")]);
            }
        }
        else if (input.Liked.Length == 0 && input.Pace == null && input.Mood == null && impression?.StyleRatings == null)
        {
            return new ValidationResult([new ValidationFailure(nameof(input), "Empty feedback.")]);
        }

        if (impression == null)
        {
            impression = new BookImpression { ActiveBookId = book.Id };
            db.BookImpressions.Add(impression);
        }

        impression.Liked = input.Liked;
        impression.Pace = input.Pace;
        impression.Mood = input.Mood;
        // Older clients omit ratings. Only an explicit empty object clears them.
        if (input.Ratings != null)
        {
            impression.StyleRatings = input.Ratings.Count == 0 ? null :
                ReadingStyle.Keys.Select(key => input.Ratings.GetValueOrDefault(key)).ToArray();
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new ValidationResult();
    }
}
