using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Commands.ReaderFiles;
using BookActivity.Domain.Diary;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.ReadingTimers;

internal sealed class ReadingTimerHandler(IDbContext db, ISender sender, TimeProvider clock)
    : IRequestHandler<ReadingTimer, TimerResult>, IRequestHandler<RecordReaderActivity, TimerResult>
{
    internal static string TimerLock(Guid userId) => $"reading-timer:{userId}";

    public async Task<TimerResult> Handle(RecordReaderActivity request, CancellationToken ct)
    {
        if (!(await new RecordReaderActivityValidator().ValidateAsync(request, ct)).IsValid)
        {
            return new(ReaderFileStatus.Invalid);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.AcquireLockAsync(TimerLock(request.UserId), ct);
        var file = await db.ReaderFiles
            .Where(f => f.ActiveBookId == request.ActiveBookId && f.ActiveBook.UserId == request.UserId &&
                f.ActiveBook.PaperPageCount == null)
            .Select(f => new { f.Version, f.PageCount, f.ActiveBook.ReadingFraction, f.ActiveBook.ReadingNumber })
            .SingleOrDefaultAsync(ct);
        if (file == null)
        {
            return new(ReaderFileStatus.NotFound);
        }

        var sessions = db.ReadingSessions.Where(s => s.UserId == request.UserId);
        if (file.Version != request.FileVersion || file.ReadingNumber != request.ReadingNumber ||
            await sessions.AnyAsync(s => s.FinishedAt == null, ct))
        {
            return new(ReaderFileStatus.Conflict);
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var session = await db.ReadingSessions.SingleOrDefaultAsync(s => s.Id == request.SessionId, ct);
        if (session == null)
        {
            // A lost opening request can be recovered up to the first checkpoint.
            var start = now.AddSeconds(-Math.Min(request.Seconds, 30));
            session = new ReadingSession
            {
                Id = request.SessionId,
                UserId = request.UserId,
                ActiveBookId = request.ActiveBookId,
                ReadingNumber = file.ReadingNumber,
                StartedAt = start,
                FinishedAt = start,
                StartProgress = file.ReadingFraction,
                EndProgress = file.ReadingFraction,
                PageCount = file.PageCount
            };
            db.ReadingSessions.Add(session);
        }
        else if (session.UserId != request.UserId || session.ActiveBookId != request.ActiveBookId ||
            session.ReadingNumber != file.ReadingNumber)
        {
            return new(ReaderFileStatus.Conflict);
        }

        // Each checkpoint is already closed, even if the browser never sends another request.
        var end = session.StartedAt.AddSeconds(request.Seconds);
        if (end > now)
        {
            end = now;
        }

        var advanced = end > session.FinishedAt;
        if (advanced)
        {
            // Reports from other tabs can arrive in either order. Subtract only their covered intervals.
            var from = session.FinishedAt.Value;
            var overlaps = await sessions
                .Where(s => s.Id != request.SessionId && s.DurationSeconds > 0 &&
                    s.StartedAt < end && s.FinishedAt > from)
                .OrderBy(s => s.StartedAt)
                .Select(s => new { s.StartedAt, End = s.FinishedAt.Value })
                .ToListAsync(ct);
            var uncovered = TimeSpan.Zero;
            foreach (var other in overlaps)
            {
                if (other.StartedAt > from)
                {
                    uncovered += other.StartedAt - from;
                }

                if (other.End > from)
                {
                    from = other.End;
                }
            }

            if (from < end)
            {
                uncovered += end - from;
            }

            var added = Math.Min((int)Math.Round(uncovered.TotalSeconds), 60);
            if (session.GoalDay.HasValue)
            {
                var day = ReadingDays.Local(end, await ReadingDays.ZoneAsync(db, request.UserId, ct));
                session.GoalSeconds = (day == session.GoalDay ? session.GoalSeconds : 0) + added;
                session.GoalDay = day;
            }

            session.DurationSeconds += added;
            session.FinishedAt = end;
            session.EndProgress = file.ReadingFraction;
            session.Version++;
        }

        await db.SaveChangesAsync(ct);
        if (advanced && session.DurationSeconds > 0)
            await GoalHistory.CheckAsync(db, request.UserId, GoalCompletion.Minutes, end, ct);

        await transaction.CommitAsync(ct);
        return new(ReaderFileStatus.Ok);
    }

    public async Task<TimerResult> Handle(ReadingTimer request, CancellationToken ct)
    {
        var starting = request.Action == TimerAction.Start;
        var finishing = request.Action == TimerAction.Finish;
        await using var transaction = starting || finishing ? await db.Database.BeginTransactionAsync(ct) : null;
        if (transaction != null)
        {
            await db.AcquireLockAsync(TimerLock(request.UserId), ct);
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

            if (finishing && session.DurationSeconds > 0)
                await GoalHistory.CheckAsync(db, request.UserId, GoalCompletion.Minutes, now, ct);

            if (transaction != null)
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
