using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Achievements;
using BookActivity.Domain.Events.ActiveBookEvent;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.ReaderFiles;

internal sealed class UpdatePaperPageHandler(IDbContext db, IMediatorHandler mediator)
    : IRequestHandler<UpdatePaperPage, ReaderFileResult>
{
    public async Task<ReaderFileResult> Handle(UpdatePaperPage request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var ownedBook = db.ActiveBooks.Where(book => book.Id == request.ActiveBookId && book.UserId == request.UserId);
        var book = await ownedBook.Select(book => new { book.BookId, book.PaperPageCount, book.ReadingFraction })
            .SingleOrDefaultAsync(ct);
        if (book?.PaperPageCount is not int total)
        {
            return new(ReaderFileStatus.NotFound);
        }

        if (request.CurrentPage < 0 || request.CurrentPage > total)
        {
            return new(ReaderFileStatus.Invalid);
        }

        var fraction = (double)request.CurrentPage / total;
        if (fraction == book.ReadingFraction)
        {
            return new(ReaderFileStatus.Ok);
        }

        if (fraction < book.ReadingFraction)
        {
            return new(ReaderFileStatus.Conflict);
        }

        var changed = await ownedBook.Where(row => row.ReadingFraction == book.ReadingFraction)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.ReadingFraction, fraction), ct);
        if (changed != 1)
        {
            return new(ReaderFileStatus.Conflict);
        }

        var progress = new UpdateActiveBookEvent(request.ActiveBookId, fraction - book.ReadingFraction,
            request.UserId, book.BookId);
        db.ReadingEvents.Add(new ReadingEvent(progress));
        await mediator.PublishEventsAsync(new[] { progress }, ct);
        if (request.CurrentPage == total)
        {
            await AchievementAwards.SaveActivityAsync(db, request.UserId, AchievementCatalog.Finished, ct);
        }
        else
        {
            await db.SaveChangesAsync(ct);
        }

        await transaction.CommitAsync(ct);
        return new(ReaderFileStatus.Ok);
    }
}
