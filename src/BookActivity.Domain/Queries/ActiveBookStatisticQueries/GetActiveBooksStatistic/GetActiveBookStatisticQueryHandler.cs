using BookActivity.Domain.Cache;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using Microsoft.EntityFrameworkCore;
using BookActivity.Domain.Constants;
using BookActivity.Domain.Events.ActiveBookEvent;
using MediatR;
using System;
using System.Collections.Generic;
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
            var activeBookStatistics = _cache.GetActiveBookStatistic(request.AppUserId);
            if (activeBookStatistics != null)
                return activeBookStatistics;

            var usersReadInfos = await _dbContext.ReadingEvents.AsNoTracking()
                .Where(e => e.UserId == request.AppUserId).ToArrayAsync(cancellationToken);

            var books = await _dbContext.ActiveBooks.Where(b => b.UserId == request.AppUserId)
                .Select(b => new { b.Id, b.BookId, b.Book.Title, b.ReadingFraction }).ToListAsync(cancellationToken);
            var totals = usersReadInfos.GroupBy(e => e.BookId).ToDictionary(g => g.Key, g => g.ToArray());
            var bookStatistics = books.Select(book =>
            {
                totals.TryGetValue(book.BookId, out var events);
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
                    CountPagesRead = events.Sum(e => e.CountPagesRead),
                    ActiveDays = events.Select(e => e.Timestamp.Date).Distinct().Count()
                };
            }).ToArray();

            if (!usersReadInfos.Any())
                return new()
                {
                    Books = bookStatistics
                };

            var progress = usersReadInfos.Where(e => e.ProgressDelta.HasValue && e.ProgressDelta > 0).ToArray();
            var today = DateTime.UtcNow.Date;

            activeBookStatistics = new()
            {
                Books = bookStatistics,
                AveragePagesReadPerDay = CalculateAveragePagesReadPerDay(usersReadInfos),
                AveragePagesReadPerWeek = CalculateAveragePagesReadPerWeek(usersReadInfos),
                AveragePagesReadPerMouth = CalculateAveragePagesReadPerMouth(usersReadInfos),
                NumberPagesReadPerYear = usersReadInfos
                    .Where(e => e.Timestamp.Date >= today.AddDays(-363) && e.Timestamp.Date <= today)
                    .Sum(e => e.CountPagesRead),
                ReadingCalendar = GetСalendarStatistics(usersReadInfos),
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

            _cache.AddActiveBookStatistic(request.AppUserId, activeBookStatistics);

            return activeBookStatistics;
        }

        private int CalculateAveragePagesReadPerDay(IEnumerable<ReadingEvent> userReadInfos)
        {
            return (int)(userReadInfos
                .GroupBy(i => i.Timestamp.Date)
                .Select(g => g.Sum(i => i.CountPagesRead))
                .Average());
        }

        private int CalculateAveragePagesReadPerMouth(IEnumerable<ReadingEvent> userReadInfos)
        {
            return (int)(userReadInfos
                .GroupBy(i => new { i.Timestamp.Year, i.Timestamp.Month })
                .Select(g => g.Sum(i => i.CountPagesRead))
                .Average());
        }

        private int CalculateAveragePagesReadPerWeek(IEnumerable<ReadingEvent> userReadInfos)
        {
            return (int)(userReadInfos
                .GroupBy(i => new { Year = ISOWeek.GetYear(i.Timestamp), Week = ISOWeek.GetWeekOfYear(i.Timestamp) })
                .Select(g => g.Sum(i => i.CountPagesRead))
                .Average());
        }

        private IEnumerable<NumberOfPagesReadPerDay> GetСalendarStatistics(IEnumerable<ReadingEvent> userReadInfos)
        {
            return userReadInfos
                .OrderBy(u => u.Timestamp.Date)
                .GroupBy(u => u.Timestamp.Date)
                .Select(g => new NumberOfPagesReadPerDay
                {
                    CountPagesRead = g.Sum(u => u.CountPagesRead),
                    Date = g.Key.ToString(CalendarDateFormat)
                });
        }
    }
}
