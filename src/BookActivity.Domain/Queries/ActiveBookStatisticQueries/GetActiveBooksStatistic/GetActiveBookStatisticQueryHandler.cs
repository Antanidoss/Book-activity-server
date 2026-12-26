using BookActivity.Domain.Cache;
using BookActivity.Domain.Diary;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using Microsoft.EntityFrameworkCore;
using MediatR;
using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Queries.ActiveBookStatisticQueries.GetActiveBooksStatistic
{
    internal sealed class GetActiveBookStatisticQueryHandler : IRequestHandler<GetActiveBookStatisticQuery,
        ActiveBooksStatistic>
    {
        private const string CalendarDateFormat = "dd-MM-yyyy";
        private readonly ActiveBookStatisticCache _cache;
        private readonly IDbContext _dbContext;

        public GetActiveBookStatisticQueryHandler(ActiveBookStatisticCache cache, IDbContext dbContext)
        {
            _cache = cache;
            _dbContext = dbContext;
        }

        public async Task<ActiveBooksStatistic> Handle(GetActiveBookStatisticQuery request,
            CancellationToken cancellationToken)
        {
            var activeBookStatistics = _cache.GetActiveBookStatistic(request.AppUserId, request.CalendarOnly);
            if (activeBookStatistics != null)
            {
                return activeBookStatistics;
            }

            var zone = await ReadingDays.ZoneAsync(_dbContext, request.AppUserId, cancellationToken);
            var today = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone).Date;
            var readings = _dbContext.ReadingEvents.AsNoTracking().Where(e => e.UserId == request.AppUserId);
            if (request.CalendarOnly)
            {
                var deltas = await readings.Where(e => e.ProgressDelta > 0)
                    .Select(e => new { e.Timestamp, e.ProgressDelta }).ToArrayAsync(cancellationToken);
                var calendar = new ActiveBooksStatistic
                {
                    Today = DateOnly.FromDateTime(today),
                    ReadingProgressCalendar = deltas.GroupBy(e => ReadingDays.Local(e.Timestamp, zone))
                        .OrderBy(g => g.Key)
                        .Select(g => new ReadingProgressPerDay
                        {
                            Date = g.Key.ToString(CalendarDateFormat),
                            Progress = g.Sum(e => e.ProgressDelta.Value) * 100
                        }).ToArray()
                };
                _cache.AddActiveBookStatistic(request.AppUserId, calendar, true);

                return calendar;
            }

            var usersReadInfos = await readings.ToArrayAsync(cancellationToken);
            foreach (var entry in usersReadInfos)
            {
                entry.Timestamp = TimeZoneInfo.ConvertTimeFromUtc(entry.Timestamp, zone);
            }

            var books = await _dbContext.ActiveBooks.Where(b => b.UserId == request.AppUserId)
                .Select(b => new { b.Id, b.BookId, b.Book.Title, b.ReadingFraction, b.ReadingNumber }).ToListAsync(cancellationToken);
            var totals = usersReadInfos.GroupBy(e => (e.ActiveBookId, e.ReadingNumber)).ToDictionary(g => g.Key, g => g.ToArray());
            var bookStatistics = books.Select(book =>
            {
                totals.TryGetValue((book.Id, book.ReadingNumber), out var events);
                events ??= Array.Empty<ReadingEvent>();
                return new BookReadingStatistic
                {
                    BookId = book.BookId,
                    ActiveBookId = book.Id,
                    ReadingPercentage = book.ReadingFraction * 100,
                    DailyProgress = events.Where(e => e.ProgressDelta.HasValue && e.ProgressDelta > 0)
                        .GroupBy(e => e.Timestamp.Date).OrderBy(g => g.Key)
                        .Select(g => new ReadingProgressPerDay
                        {
                            Date = g.Key.ToString(CalendarDateFormat),
                            Progress = g.Sum(e => e.ProgressDelta.Value) * 100
                        }).ToArray(),
                    BookTitle = book.Title,
                    Progress = events.Sum(e => e.ProgressDelta ?? 0) * 100,
                    ActiveDays = events.Select(e => e.Timestamp.Date).Distinct().Count()
                };
            }).ToArray();

            if (!usersReadInfos.Any())
                return new()
                {
                    Today = DateOnly.FromDateTime(today),
                    Books = bookStatistics
                };

            var progress = usersReadInfos.Where(e => e.ProgressDelta.HasValue && e.ProgressDelta > 0).ToArray();

            activeBookStatistics = new()
            {
                Today = DateOnly.FromDateTime(today),
                Books = bookStatistics,
                ReadingProgressCalendar = progress.GroupBy(e => e.Timestamp.Date).OrderBy(g => g.Key)
                    .Select(g => new ReadingProgressPerDay
                    {
                        Date = g.Key.ToString(CalendarDateFormat),
                        Progress = g.Sum(e => e.ProgressDelta.Value) * 100
                    }).ToArray(),
                AverageProgressPerDay = progress.Length == 0 ? 0 : progress.GroupBy(e => e.Timestamp.Date)
                    .Average(g => g.Sum(e => e.ProgressDelta.Value) * 100),
                AverageProgressPerWeek = progress.Length == 0 ? 0 : progress
                    .GroupBy(e => new
                    {
                        Year = ISOWeek.GetYear(e.Timestamp),
                        Week = ISOWeek.GetWeekOfYear(e.Timestamp)
                    })
                    .Average(g => g.Sum(e => e.ProgressDelta.Value) * 100),
                AverageProgressPerMonth = progress.Length == 0 ? 0 : progress
                    .GroupBy(e => new { e.Timestamp.Year, e.Timestamp.Month })
                    .Average(g => g.Sum(e => e.ProgressDelta.Value) * 100),
                ProgressPerYear = progress.Where(e => e.Timestamp.Date >= today.AddDays(-363)
                    && e.Timestamp.Date <= today)
                    .Sum(e => e.ProgressDelta.Value) * 100
            };

            _cache.AddActiveBookStatistic(request.AppUserId, activeBookStatistics, false);

            return activeBookStatistics;
        }

    }
}
