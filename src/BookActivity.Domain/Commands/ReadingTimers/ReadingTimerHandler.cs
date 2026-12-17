using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Commands.ReaderFiles;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.ReadingTimers;

internal sealed class ReadingTimerHandler(IDbContext db, ISender sender, TimeProvider clock)
    : IRequestHandler<ReadingTimer, TimerResult>
{
    public async Task<TimerResult> Handle(ReadingTimer request, CancellationToken ct)
    {
        var starting = request.Action == TimerAction.Start;
        await using var transaction = starting ? await db.Database.BeginTransactionAsync(ct) : null;
        if (starting)
        {
            await db.AcquireLockAsync($"reading-timer:{request.UserId}", ct);
        }

        var session = await db.ReadingSessions
            .SingleOrDefaultAsync(s => s.UserId == request.UserId && s.FinishedAt == null, ct);
        if (request.Action == TimerAction.Current && session == null)
        {
            return new(ReaderFileStatus.Ok);
        }

        if (starting && session != null)
        {
            return new(ReaderFileStatus.Conflict);
        }

        if (request.Action is not (TimerAction.Current or TimerAction.Start) &&
            (session == null || session.Id != request.SessionId || session.Version != request.Version))
        {
            return new(ReaderFileStatus.Conflict);
        }

        var bookId = session?.ActiveBookId ?? request.ActiveBookId;
        var book = await db.ActiveBooks.Where(b => b.UserId == request.UserId && b.Id == bookId)
            .Select(b => new { b.Book.Title, b.PaperPageCount, b.TimeOfUpdate, b.ReadingFraction, b.ReadingNumber })
            .SingleOrDefaultAsync(ct);
        if (book == null)
        {
            return new(ReaderFileStatus.NotFound);
        }

        var now = clock.GetUtcNow().UtcDateTime;
        if (starting)
        {
            session = new ReadingSession
            {
                UserId = request.UserId,
                ActiveBookId = bookId,
                ReadingNumber = book.ReadingNumber,
                StartedAt = now,
                RunningSince = now,
                StartProgress = book.ReadingFraction
            };
            db.ReadingSessions.Add(session);
        }

        if (request.Action is not (TimerAction.Current or TimerAction.Cancel) &&
            session.ReadingNumber != book.ReadingNumber)
        {
            return new(ReaderFileStatus.Conflict);
        }

        try
        {
            switch (request.Action)
            {
                case TimerAction.Current:
                case TimerAction.Start:
                    break;
                case TimerAction.Cancel:
                    db.ReadingSessions.Remove(session);
                    await db.SaveChangesAsync(ct);
                    return new(ReaderFileStatus.Ok);
                case TimerAction.Resume when session.RunningSince == null:
                    session.RunningSince = now;
                    session.Version++;
                    break;
                case TimerAction.Pause when session.RunningSince != null:
                    session.Stop(now);
                    break;
                case TimerAction.Finish:
                    if (book.PaperPageCount.HasValue && request.ExpectedUpdate?.UtcDateTime != book.TimeOfUpdate)
                    {
                        return new(ReaderFileStatus.Conflict);
                    }

                    if (book.PaperPageCount.HasValue != request.CurrentPage.HasValue)
                    {
                        return new(ReaderFileStatus.Invalid);
                    }

                    session.Stop(now);
                    session.FinishedAt = now;
                    session.EndProgress = book.ReadingFraction;
                    session.PageCount = book.PaperPageCount ?? await db.ReaderFiles
                        .Where(f => f.ActiveBookId == bookId).Select(f => f.PageCount).SingleOrDefaultAsync(ct);
                    if (book.PaperPageCount is int total && request.CurrentPage is int page)
                    {
                        // Save the tracked session in the same transaction as the versioned page update.
                        session.EndProgress = (double)page / total;
                        var result = await sender.Send(new UpdatePaperPage(
                            bookId, request.UserId, page, request.ExpectedUpdate), ct);
                        if (result.Status != ReaderFileStatus.Ok)
                        {
                            db.Entry(session).State = EntityState.Detached;
                            return new(result.Status);
                        }
                    }

                    break;
                default:
                    return new(ReaderFileStatus.Conflict);
            }

            if (request.Action != TimerAction.Current)
            {
                await db.SaveChangesAsync(ct);
            }

            if (starting)
            {
                await transaction.CommitAsync(ct);
            }
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ClearChangeTracker();
            return new(ReaderFileStatus.Conflict);
        }

        return new(ReaderFileStatus.Ok, new TimerSnapshot(session.Id, session.Version, bookId, book.Title,
            session.ElapsedSeconds(now), session.RunningSince == null, session.StartProgress,
            session.EndProgress ?? book.ReadingFraction, book.PaperPageCount,
            DateTime.SpecifyKind(book.TimeOfUpdate, DateTimeKind.Utc)));
    }
}
