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
    IRequestHandler<GetReaderPosition, ReaderPositionResult>, IRequestHandler<UpdateReaderPosition,
        ReaderPositionResult>
{
    public async Task<ReaderPositionResult> Handle(GetReaderPosition request, CancellationToken ct)
    {
        var state = await db.ReaderFiles.AsNoTracking()
            .Where(f => f.ActiveBookId == request.ActiveBookId && f.ActiveBook.UserId == request.UserId)
            .Select(f => new ReaderPositionData(f.Version, f.FileName, f.Position, f.PositionVersion,
                f.ActiveBook.ProgressRestorePending))
            .SingleOrDefaultAsync(ct);
        return state == null ? new(ReaderPositionStatus.NotFound) : new(ReaderPositionStatus.Ok, state);
    }

    public async Task<ReaderPositionResult> Handle(UpdateReaderPosition request, CancellationToken ct)
    {
        var update = request.Input;
        if (!new ReaderPositionInputValidation().Validate(request).IsValid)
            return new(ReaderPositionStatus.Invalid);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var file = await db.ReaderFiles.Where(f => f.ActiveBookId == request.ActiveBookId
            && f.ActiveBook.UserId == request.UserId)
            .Select(f => new
            {
                f.Version,
                f.PositionVersion,
                f.FileName,
                f.ActiveBook.TotalNumberPages,
                f.ActiveBook.NumberPagesRead,
                f.ActiveBook.ReadingFraction,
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
        if (file.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) && file.TotalNumberPages.HasValue)
        {
            if (!update.Position.StartsWith("page:", StringComparison.Ordinal) ||
                !int.TryParse(update.Position.AsSpan(5), out pages)
                    || pages <= 0 || pages > file.TotalNumberPages.Value ||
                (update.Page.HasValue && update.Page.Value != pages))
                return new(ReaderPositionStatus.Invalid);
            fraction = (double)pages / file.TotalNumberPages.Value;
        }

        var positionVersion = Guid.NewGuid();
        try
        {
            var updated = await db.ReaderFiles.Where(f => f.ActiveBookId == request.ActiveBookId
                && f.ActiveBook.UserId == request.UserId &&
                f.Version == update.FileVersion && f.PositionVersion == update.PositionVersion &&
                f.ActiveBook.TotalNumberPages == file.TotalNumberPages)
                .ExecuteUpdateAsync(setters => setters.SetProperty(f => f.Position, update.Position)
                    .SetProperty(f => f.PositionVersion, positionVersion), ct);
            if (updated != 1)
                return new(ReaderPositionStatus.Conflict);

            if (file.ProgressRestorePending || fraction > file.ReadingFraction)
            {
                var progressUpdated = await db.ActiveBooks.Where(b => b.Id == request.ActiveBookId &&
                    b.UserId == request.UserId && b.ReadingFraction == file.ReadingFraction &&
                    b.ProgressRestorePending == file.ProgressRestorePending
                        && b.TotalNumberPages == file.TotalNumberPages)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(b => b.ReadingFraction, fraction)
                        .SetProperty(b => b.ProgressRestorePending, false), ct);
                if (progressUpdated != 1)
                    return new(ReaderPositionStatus.Conflict);
                if (!file.ProgressRestorePending)
                {
                    var progressEvent = new UpdateActiveBookEvent(
                        request.ActiveBookId, fraction - file.ReadingFraction, request.UserId, file.BookId);
                    db.ReadingEvents.Add(new ReadingEvent(progressEvent));
                    await mediator.PublishEventsAsync(new[] { progressEvent }, ct);
                }
            }

            if (!file.ProgressRestorePending && pages > file.NumberPagesRead)
            {
                var result = await mediator.SendCommandAsync(new UpdateActiveBookCommand
                {
                    Id = request.ActiveBookId,
                    NumberPagesRead = pages,
                    UserId = request.UserId
                }, ct);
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
