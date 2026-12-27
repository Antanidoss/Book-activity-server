using BookActivity.Domain.Cache;
using BookActivity.Domain.Diary;
using BookActivity.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;
using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Queries.ActiveBookStatisticQueries.GetActiveBooksStatistic
{
    internal sealed class GetActiveBookStatisticQueryHandler(CatalogCache cache, IDbContext db)
        : IRequestHandler<GetActiveBookStatisticQuery, ActiveBooksStatistic>
    {
        public Task<ActiveBooksStatistic> Handle(GetActiveBookStatisticQuery request, CancellationToken ct) =>
            cache.GetForUserAsync(CatalogPart.ReadingStatistics, request.AppUserId, request.CalendarOnly,
                TimeSpan.FromSeconds(30),
                () => LoadAsync(request.AppUserId, request.CalendarOnly, ct), ct);

        private async Task<ActiveBooksStatistic> LoadAsync(Guid userId, bool calendarOnly,
            CancellationToken ct)
        {
            var zone = await ReadingDays.ZoneAsync(db, userId, ct);
            var today = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone).Date;
            var zoneId = ReadingDays.ZoneId(zone);
            if (calendarOnly)
            {
                var calendar = await db.ReadingEvents.Where(e => e.UserId == userId && e.ProgressDelta > 0)
                    .GroupBy(e => TimeZoneInfo.ConvertTimeBySystemTimeZoneId(e.Timestamp, zoneId).Date)
                    .Select(g => new
                    {
                        Day = g.Key,
                        Progress = g.Sum(e => e.ProgressDelta.Value)
                    })
                    .OrderBy(d => d.Day).ToArrayAsync(ct);

                return new ActiveBooksStatistic
                {
                    Today = DateOnly.FromDateTime(today),
                    ReadingProgressCalendar = calendar.Select(d => CalendarEntry(d.Day, d.Progress)).ToArray()
                };
            }

            var days = await db.ReadingEvents.Where(e => e.UserId == userId)
                .GroupBy(e => new
                {
                    e.ActiveBookId,
                    e.ReadingNumber,
                    Day = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(e.Timestamp, zoneId).Date
                })
                .Select(g => new
                {
                    g.Key.ActiveBookId,
                    g.Key.ReadingNumber,
                    g.Key.Day,
                    Progress = g.Sum(e => e.ProgressDelta ?? 0),
                    Positive = g.Sum(e => e.ProgressDelta > 0 ? e.ProgressDelta.Value : 0)
                })
                .OrderBy(d => d.Day)
                .ToArrayAsync(ct);

            var books = await db.ActiveBooks.Where(b => b.UserId == userId)
                .Select(b => new { b.Id, b.BookId, b.Book.Title, b.ReadingFraction, b.ReadingNumber })
                .ToArrayAsync(ct);
            var byReading = days.ToLookup(d => (d.ActiveBookId, d.ReadingNumber));
            var bookStatistics = books.Select(book =>
            {
                var reading = byReading[(book.Id, book.ReadingNumber)];
                return new BookReadingStatistic
                {
                    BookId = book.BookId,
                    ActiveBookId = book.Id,
                    ReadingPercentage = book.ReadingFraction * 100,
                    DailyProgress = reading.Where(d => d.Positive > 0)
                        .Select(d => CalendarEntry(d.Day, d.Positive)).ToArray(),
                    BookTitle = book.Title,
                    Progress = reading.Sum(d => d.Progress) * 100,
                    ActiveDays = reading.Count()
                };
            }).ToArray();

            var progress = days.Where(d => d.Positive > 0).GroupBy(d => d.Day)
                .Select(g => new { Day = g.Key, Total = g.Sum(d => d.Positive) }).ToArray();

            return new ActiveBooksStatistic
            {
                Today = DateOnly.FromDateTime(today),
                Books = bookStatistics,
                ReadingProgressCalendar = days.Length == 0 ? null : progress
                    .Select(d => CalendarEntry(d.Day, d.Total)).ToArray(),
                AverageProgressPerDay = progress.Length == 0 ? 0 : progress.Average(d => d.Total * 100),
                AverageProgressPerWeek = progress.Length == 0 ? 0 : progress
                    .GroupBy(d => (ISOWeek.GetYear(d.Day), ISOWeek.GetWeekOfYear(d.Day)))
                    .Average(g => g.Sum(d => d.Total) * 100),
                AverageProgressPerMonth = progress.Length == 0 ? 0 : progress
                    .GroupBy(d => (d.Day.Year, d.Day.Month))
                    .Average(g => g.Sum(d => d.Total) * 100),
                ProgressPerYear = progress.Where(d => d.Day >= today.AddDays(-363) && d.Day <= today)
                    .Sum(d => d.Total) * 100
            };
        }

        private static ReadingProgressPerDay CalendarEntry(DateTime day, double progress) => new()
        {
            Date = day.ToString("dd-MM-yyyy"),
            Progress = progress * 100
        };
    }
}
