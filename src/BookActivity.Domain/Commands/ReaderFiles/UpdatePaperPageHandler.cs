using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Cache;
using BookActivity.Domain.Achievements;
using BookActivity.Domain.Diary;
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
        await using var transaction = db.Database.CurrentTransaction == null
            ? await db.Database.BeginTransactionAsync(ct) : null;
        var ownedBook = db.ActiveBooks.Where(book => book.Id == request.ActiveBookId && book.UserId == request.UserId);
        var book = await ownedBook
            .Select(book => new { book.BookId, book.ReadingNumber, book.PaperPageCount, book.ReadingFraction, book.TimeOfUpdate })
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

        // An unversioned retry cannot distinguish the current reading from an earlier one.
        var staleUpdate = request.ExpectedUpdate is DateTimeOffset expectedUpdate
            ? expectedUpdate.UtcDateTime != book.TimeOfUpdate
            : book.ReadingNumber > 1 || fraction < book.ReadingFraction;
        if (staleUpdate)
        {
            return new(ReaderFileStatus.Conflict);
        }

        // PostgreSQL stores timestamps at microsecond precision.
        var updateTime = new DateTime(Math.Max(DateTime.UtcNow.Ticks, book.TimeOfUpdate.Ticks + 10), DateTimeKind.Utc);
        var changed = await ownedBook
            .Where(row => row.TimeOfUpdate == book.TimeOfUpdate && row.ReadingFraction == book.ReadingFraction)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.ReadingFraction, fraction)
                .SetProperty(row => row.TimeOfUpdate, updateTime), ct);
        if (changed != 1)
        {
            return new(ReaderFileStatus.Conflict);
        }

        var progress = new UpdateActiveBookEvent(request.ActiveBookId, fraction - book.ReadingFraction,
            request.UserId, book.BookId);
        ReadingEvent entry = null;
        if (fraction > book.ReadingFraction)
        {
            entry = new ReadingEvent(progress)
            {
                ReadingNumber = book.ReadingNumber,
                Pages = request.CurrentPage - (int)Math.Round(book.ReadingFraction * total)
            };
            db.ReadingEvents.Add(entry);
        }

        if (fraction == 1 || book.ReadingFraction == 1)
        {
            if (book.ReadingNumber == 1)
            {
                db.InvalidateAfterCommit(CatalogPart.ReaderCount, Guid.Empty);
            }

            DateTime? finished = fraction == 1 ? updateTime : null;
            await db.BookReadings.Where(r => r.ActiveBookId == request.ActiveBookId && r.Number == book.ReadingNumber)
                .ExecuteUpdateAsync(set => set.SetProperty(r => r.FinishedAt, finished), ct);
        }

        if (request.CurrentPage == total)
        {
            await AchievementAwards.SaveActivityAsync(db, request.UserId, AchievementCatalog.Finished, ct);
        }
        else
        {
            await db.SaveChangesAsync(ct);
        }

        if (entry != null)
        {
            await ReadingDays.CheckAwardAsync(db, entry, ct);
        }

        db.InvalidateAfterCommit(CatalogPart.LibraryPage, request.UserId);
        db.InvalidateAfterCommit(CatalogPart.Diary, request.UserId);
        db.InvalidateAfterCommit(CatalogPart.ReadingStatistics, request.UserId);
        if (transaction != null)
            await transaction.CommitAsync(ct);

        await mediator.PublishEventsAsync(new[] { progress }, CancellationToken.None);

        return new(ReaderFileStatus.Ok);
    }
}
