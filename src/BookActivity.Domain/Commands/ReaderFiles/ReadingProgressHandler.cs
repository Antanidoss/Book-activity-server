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

internal sealed class ReadingProgressHandler(IDbContext db, IMediatorHandler mediator)
    : IRequestHandler<UpdatePaperPage, ReaderFileResult>, IRequestHandler<CompleteReading, ReaderFileResult>
{
    public Task<ReaderFileResult> Handle(UpdatePaperPage request, CancellationToken ct) =>
        UpdateAsync(request.ActiveBookId, request.UserId, request.CurrentPage, request.ExpectedUpdate, ct);

    public Task<ReaderFileResult> Handle(CompleteReading request, CancellationToken ct) =>
        UpdateAsync(request.ActiveBookId, request.UserId, null, request.ExpectedUpdate, ct);

    private async Task<ReaderFileResult> UpdateAsync(
        Guid activeBookId, Guid userId, int? paperPage, DateTimeOffset? expectedUpdate, CancellationToken ct)
    {
        await using var transaction = db.Database.CurrentTransaction == null
            ? await db.Database.BeginTransactionAsync(ct) : null;
        var ownedBook = db.ActiveBooks.Where(book => book.Id == activeBookId && book.UserId == userId);
        var book = await ownedBook
            .Select(book => new
            {
                book.BookId,
                book.ReadingNumber,
                book.PaperPageCount,
                book.ReadingFraction,
                book.TimeOfUpdate
            })
            .SingleOrDefaultAsync(ct);
        if (book == null)
        {
            return new(ReaderFileStatus.NotFound);
        }

        var fraction = 1d;
        if (paperPage is int page)
        {
            if (book.PaperPageCount is not int total)
            {
                return new(ReaderFileStatus.NotFound);
            }

            if (page < 0 || page > total)
            {
                return new(ReaderFileStatus.Invalid);
            }

            fraction = (double)page / total;
        }

        if (fraction == book.ReadingFraction)
        {
            return new(ReaderFileStatus.Ok);
        }

        // An unversioned retry cannot distinguish the current reading from an earlier one.
        var staleUpdate = expectedUpdate is DateTimeOffset expected
            ? expected.UtcDateTime != book.TimeOfUpdate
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
                .SetProperty(row => row.ProgressRestorePending, false)
                .SetProperty(row => row.TimeOfUpdate, updateTime), ct);
        if (changed != 1)
        {
            return new(ReaderFileStatus.Conflict);
        }

        var progress = new UpdateActiveBookEvent(activeBookId, fraction - book.ReadingFraction, userId, book.BookId);
        ReadingEvent entry = null;
        if (fraction > book.ReadingFraction)
        {
            var pageCount = book.PaperPageCount ?? await db.ReaderFiles
                .Where(file => file.ActiveBookId == activeBookId)
                .Select(file => file.PageCount)
                .SingleOrDefaultAsync(ct);
            entry = new ReadingEvent(progress)
            {
                ReadingNumber = book.ReadingNumber,
                // A null page count in the event makes the diary infer pages from a later upload.
                Pages = pageCount is int count
                    ? (paperPage ?? count) - (int)Math.Round(book.ReadingFraction * count)
                    : 0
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
            await db.BookReadings.Where(r => r.ActiveBookId == activeBookId && r.Number == book.ReadingNumber)
                .ExecuteUpdateAsync(set => set.SetProperty(r => r.FinishedAt, finished), ct);
        }

        if (fraction == 1)
        {
            await AchievementAwards.SaveActivityAsync(db, userId, AchievementCatalog.Finished, ct);
        }
        else
        {
            await db.SaveChangesAsync(ct);
        }

        if (entry != null)
        {
            await ReadingDays.CheckAwardAsync(db, entry, ct);
        }

        db.InvalidateAfterCommit(CatalogPart.LibraryPage, userId);
        db.InvalidateAfterCommit(CatalogPart.Diary, userId);
        db.InvalidateAfterCommit(CatalogPart.ReadingStatistics, userId);
        if (transaction != null)
        {
            await transaction.CommitAsync(ct);
        }

        await mediator.PublishEventsAsync(new[] { progress }, CancellationToken.None);

        return new(ReaderFileStatus.Ok);
    }
}
