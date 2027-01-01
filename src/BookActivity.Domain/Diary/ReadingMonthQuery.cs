using BookActivity.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Diary;

internal sealed class ReadingMonthQuery(IDbContext db) : IRequestHandler<GetReadingMonth, ReadingMonth>
{
    public async Task<ReadingMonth> Handle(GetReadingMonth request, CancellationToken ct)
    {
        var (user, month) = request;
        var zone = await ReadingDays.ZoneAsync(db, user, ct);
        var next = month.AddMonths(1);
        // Bound the UTC scans even if a local midnight is skipped or repeated.
        var earliest = month.AddDays(-1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var until = next.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var owned = db.ActiveBooks.Where(b => b.UserId == user);
        var readings = from period in db.BookReadings
                       join book in owned on period.ActiveBookId equals book.Id
                       where period.FinishedAt >= earliest && period.FinishedAt < until
                       select new
                       {
                           book.BookId,
                           book.Book.Title,
                           period.ActiveBookId,
                           period.Number,
                           period.FinishedAt
                       };
        var finished = new HashSet<Guid>();
        var withoutProgress = new HashSet<(Guid, int)>();
        var titles = new HashSet<string>();
        await foreach (var reading in readings.AsAsyncEnumerable().WithCancellation(ct))
        {
            var day = ReadingDays.Local(reading.FinishedAt.Value, zone);
            if (day >= month && day < next)
            {
                finished.Add(reading.BookId);
                withoutProgress.Add((reading.ActiveBookId, reading.Number));
                titles.Add(reading.Title);
            }
        }

        var events = from entry in db.ReadingEvents
                     join book in owned on entry.ActiveBookId equals book.Id
                     where entry.UserId == user && entry.ProgressDelta > 0 &&
                         entry.Timestamp >= earliest && entry.Timestamp < until
                     select new
                     {
                         book.Book.Title,
                         entry.ActiveBookId,
                         entry.ReadingNumber,
                         entry.Timestamp,
                         entry.Pages,
                         entry.ProgressDelta,
                         book.PaperPageCount
                     };
        var days = new HashSet<DateOnly>();
        var pages = 0L;
        var incomplete = false;
        await foreach (var entry in events.AsAsyncEnumerable().WithCancellation(ct))
        {
            var day = ReadingDays.Local(entry.Timestamp, zone);
            if (day < month || day >= next)
            {
                continue;
            }

            days.Add(day);
            titles.Add(entry.Title);
            withoutProgress.Remove((entry.ActiveBookId, entry.ReadingNumber));

            // A replacement file can have a different page count from the original edition.
            if (entry.Pages is > 0)
            {
                pages += entry.Pages.Value;
            }
            else if (entry.Pages == null && entry.PaperPageCount is int count)
            {
                pages += (int)Math.Round(entry.ProgressDelta.Value * count);
            }
            else
            {
                incomplete = true;
            }
        }

        var streak = ReadingDays.Streak(days, next.AddDays(-1)).Record;

        return new ReadingMonth(finished.Count, pages, incomplete || withoutProgress.Count > 0,
            days.Count, streak, titles.Order().ToArray());
    }
}
