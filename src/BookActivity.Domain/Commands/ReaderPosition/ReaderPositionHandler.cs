using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Commands.ActiveBookCommands;
using BookActivity.Domain.Events.ActiveBookEvent;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.ReaderPosition;

internal sealed class ReaderPositionHandler(IDbContext db, IMediatorHandler mediator) :
    IRequestHandler<GetReaderPosition, ReaderPositionResult>, IRequestHandler<UpdateReaderPosition, ReaderPositionResult>
{
    public async Task<ReaderPositionResult> Handle(GetReaderPosition request, CancellationToken ct)
    {
        var state = await db.ReaderFiles.AsNoTracking().Where(f => f.ActiveBookId == request.ActiveBookId && f.ActiveBook.UserId == request.UserId)
            .Select(f => new ReaderPositionData(f.Version, f.FileName, f.Position, f.PositionVersion, f.ActiveBook.ProgressRestorePending))
            .SingleOrDefaultAsync(ct);
        return state == null ? new(ReaderPositionStatus.NotFound) : new(ReaderPositionStatus.Ok, state);
    }

    public async Task<ReaderPositionResult> Handle(UpdateReaderPosition request, CancellationToken ct)
    {
        var update = request.Input;
        if (update == null || string.IsNullOrWhiteSpace(update.Position) || update.Position.Length > 2048 ||
            !double.IsFinite(update.Fraction) || update.Fraction < 0 || update.Fraction > 1 || update.Page is <= 0)
            return new(ReaderPositionStatus.Invalid);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var file = await db.ReaderFiles.Where(f => f.ActiveBookId == request.ActiveBookId && f.ActiveBook.UserId == request.UserId)
            .Select(f => new { f.Version, f.PositionVersion, f.ActiveBook.TotalNumberPages, f.ActiveBook.NumberPagesRead, f.ActiveBook.ReadingFraction, f.ActiveBook.ProgressRestorePending, f.ActiveBook.BookId })
            .SingleOrDefaultAsync(ct);
        if (file == null)
            return new(ReaderPositionStatus.NotFound);
        if (file.Version != update.FileVersion || file.PositionVersion != update.PositionVersion)
            return new(ReaderPositionStatus.Conflict);

        var pages = file.TotalNumberPages.HasValue
            ? update.Page.HasValue ? Math.Min(update.Page.Value, file.TotalNumberPages.Value) : (int)Math.Floor(file.TotalNumberPages.Value * update.Fraction)
            : 0;
        var positionVersion = Guid.NewGuid();
        try
        {
            var updated = await db.ReaderFiles.Where(f => f.ActiveBookId == request.ActiveBookId && f.ActiveBook.UserId == request.UserId &&
                f.Version == update.FileVersion && f.PositionVersion == update.PositionVersion)
                .ExecuteUpdateAsync(setters => setters.SetProperty(f => f.Position, update.Position)
                    .SetProperty(f => f.PositionVersion, positionVersion), ct);
            if (updated != 1)
                return new(ReaderPositionStatus.Conflict);

            if (file.ProgressRestorePending || update.Fraction > file.ReadingFraction)
            {
                var progressUpdated = await db.ActiveBooks.Where(b => b.Id == request.ActiveBookId && b.UserId == request.UserId && b.ReadingFraction == file.ReadingFraction && b.ProgressRestorePending == file.ProgressRestorePending)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(b => b.ReadingFraction, update.Fraction).SetProperty(b => b.ProgressRestorePending, false), ct);
                if (progressUpdated != 1)
                    return new(ReaderPositionStatus.Conflict);
                if (!file.ProgressRestorePending)
                {
                    var progressEvent = new UpdateActiveBookEvent(request.ActiveBookId, update.Fraction - file.ReadingFraction, request.UserId, file.BookId);
                    db.ReadingEvents.Add(new ReadingEvent(progressEvent));
                    await mediator.PublishEventsAsync(new[] { progressEvent }, ct);
                }
            }

            if (!file.ProgressRestorePending && pages > file.NumberPagesRead)
            {
                var result = await mediator.SendCommandAsync(new UpdateActiveBookCommand { Id = request.ActiveBookId, NumberPagesRead = pages, UserId = request.UserId }, ct);
                if (!result.IsValid)
                    return new(ReaderPositionStatus.Conflict);
            }

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return new(ReaderPositionStatus.Ok, PositionVersion: positionVersion);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(ReaderPositionStatus.Conflict);
        }
    }
}
