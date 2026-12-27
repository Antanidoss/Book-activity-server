using BookActivity.Domain.Cache;
using BookActivity.Domain.Achievements;
using BookActivity.Domain.Diary;
using BookActivity.Domain.Commands.ReadingTimers;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Events.ActiveBookEvent;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.ReaderPosition;

internal sealed class ReaderPositionHandler(IDbContext db, IMediatorHandler mediator) :
    IRequestHandler<GetReaderPosition, ReaderPositionResult>, IRequestHandler<UpdateReaderPosition,
        ReaderPositionResult>
{
    public async Task<ReaderPositionResult> Handle(GetReaderPosition request, CancellationToken ct)
    {
        var state = await db.ReaderFiles.AsNoTracking()
            .Where(f => f.ActiveBookId == request.ActiveBookId && f.ActiveBook.UserId == request.UserId)
            .Select(f => new ReaderPositionData(f.Version, f.FileName, f.Position, f.PositionVersion,
                f.ActiveBook.ProgressRestorePending, f.ActiveBook.ReadingNumber, f.ActiveBook.Book.Title))
            .SingleOrDefaultAsync(ct);
        return state == null ? new(ReaderPositionStatus.NotFound) : new(ReaderPositionStatus.Ok, state);
    }

    public async Task<ReaderPositionResult> Handle(UpdateReaderPosition request, CancellationToken ct)
    {
        var update = request.Input;
        if (!new ReaderPositionInputValidation().Validate(request).IsValid)
            return new(ReaderPositionStatus.Invalid);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (update.SessionId.HasValue)
        {
            await db.AcquireLockAsync(ReadingTimerHandler.TimerLock(request.UserId), ct);
        }

        var file = await db.ReaderFiles.Where(f => f.ActiveBookId == request.ActiveBookId
            && f.ActiveBook.UserId == request.UserId)
            .Select(f => new
            {
                f.Version,
                f.PositionVersion,
                f.FileName,
                f.PageCount,
                f.FarthestPageRead,
                f.ActiveBook.ReadingFraction,
                f.ActiveBook.ReadingNumber,
                f.ActiveBook.ProgressRestorePending,
                f.ActiveBook.BookId
            })
            .SingleOrDefaultAsync(ct);
        if (file == null)
            return new(ReaderPositionStatus.NotFound);
        if (file.Version != update.FileVersion || file.PositionVersion != update.PositionVersion)
            return new(ReaderPositionStatus.Conflict);

        var pages = 0;
        var fraction = update.Fraction;
        if (file.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            if (!file.PageCount.HasValue || file.PageCount <= 0 ||
                !update.Position.StartsWith("page:", StringComparison.Ordinal) ||
                !int.TryParse(update.Position.AsSpan(5), out pages)
                    || pages <= 0 || pages > file.PageCount.Value ||
                (update.Page.HasValue && update.Page.Value != pages))
                return new(ReaderPositionStatus.Invalid);
            fraction = (double)pages / file.PageCount.Value;
        }

        var positionVersion = Guid.NewGuid();
        var farthestPageRead = Math.Max(pages, file.FarthestPageRead);
        try
        {
            var updated = await db.ReaderFiles.Where(f => f.ActiveBookId == request.ActiveBookId
                && f.ActiveBook.UserId == request.UserId &&
                f.Version == update.FileVersion && f.PositionVersion == update.PositionVersion &&
                f.PageCount == file.PageCount)
                .ExecuteUpdateAsync(setters => setters.SetProperty(f => f.Position, update.Position)
                    .SetProperty(f => f.FarthestPageRead, farthestPageRead)
                    .SetProperty(f => f.PositionVersion, positionVersion), ct);
            if (updated != 1)
                return new(ReaderPositionStatus.Conflict);

            ReadingEvent entry = null;
            if (file.ProgressRestorePending || fraction > file.ReadingFraction)
            {
                var progressUpdated = await db.ActiveBooks.Where(b => b.Id == request.ActiveBookId &&
                    b.UserId == request.UserId && b.ReadingFraction == file.ReadingFraction &&
                    b.ProgressRestorePending == file.ProgressRestorePending)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(b => b.ReadingFraction, fraction)
                        .SetProperty(b => b.TimeOfUpdate, DateTime.UtcNow)
                        .SetProperty(b => b.ProgressRestorePending, false), ct);
                if (progressUpdated != 1)
                    return new(ReaderPositionStatus.Conflict);

                db.InvalidateAfterCommit(CatalogPart.LibraryPage, request.UserId);
                db.InvalidateAfterCommit(CatalogPart.Diary, request.UserId);
                db.InvalidateAfterCommit(CatalogPart.ReadingStatistics, request.UserId);
                if (file.ReadingNumber == 1 && (fraction >= 1) != (file.ReadingFraction >= 1))
                {
                    db.InvalidateAfterCommit(CatalogPart.ReaderCount, Guid.Empty);
                }

                // The final checkpoint may arrive before the last page when the tab closes.
                if (update.SessionId is Guid sessionId)
                {
                    var changed = await db.ReadingSessions.Where(s => s.Id == sessionId && s.UserId == request.UserId &&
                            s.ActiveBookId == request.ActiveBookId && s.ReadingNumber == file.ReadingNumber &&
                            s.FinishedAt != null)
                        .ExecuteUpdateAsync(set => set.SetProperty(s => s.EndProgress, fraction), ct);
                    if (changed > 0)
                    {
                        db.InvalidateAfterCommit(CatalogPart.DiarySessions, request.UserId);
                    }
                }

                if (!file.ProgressRestorePending)
                {
                    var progressEvent = new UpdateActiveBookEvent(
                        request.ActiveBookId, fraction - file.ReadingFraction, request.UserId, file.BookId);
                    entry = new ReadingEvent(progressEvent)
                    {
                        ReadingNumber = file.ReadingNumber,
                        Pages = file.PageCount is int total ? (int)Math.Round(progressEvent.ProgressDelta.Value * total) : null
                    };
                    db.ReadingEvents.Add(entry);
                    await mediator.PublishEventsAsync(new[] { progressEvent }, ct);
                }
            }

            if (fraction >= 1 && (file.ReadingFraction < 1 || file.ProgressRestorePending))
            {
                await db.BookReadings.Where(r => r.ActiveBookId == request.ActiveBookId && r.Number == file.ReadingNumber)
                    .ExecuteUpdateAsync(set => set.SetProperty(r => r.FinishedAt, DateTime.UtcNow), ct);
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

            await transaction.CommitAsync(ct);
            return new(ReaderPositionStatus.Ok, PositionVersion: positionVersion);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(ReaderPositionStatus.Conflict);
        }
    }
}
