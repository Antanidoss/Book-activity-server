using BookActivity.Domain.Cache;
using BookActivity.Domain.Diary;
using BookActivity.Domain.Constants;
using BookActivity.Domain.Events.ActiveBookEvent;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Specifications.BookSpecs;
using MediatR;
using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Queries.ActiveBookStatisticQueries.GetActiveBooksStatisticByDay
{
    internal sealed class GetActiveBooksStatisticByDayQueryHandler
        : IRequestHandler<GetActiveBooksStatisticByDayQuery, IEnumerable<ActiveBookStatisticByDay>>
    {
        private readonly ActiveBookStatisticCache _cache;
        private readonly IDbContext _efDbContext;

        public GetActiveBooksStatisticByDayQueryHandler(ActiveBookStatisticCache cache, IDbContext efDbContext)
        {
            _cache = cache;
            _efDbContext = efDbContext;
        }

        public async Task<IEnumerable<ActiveBookStatisticByDay>> Handle(
            GetActiveBooksStatisticByDayQuery request, CancellationToken cancellationToken)
        {
            var zone = await ReadingDays.ZoneAsync(_efDbContext, request.AppUserId, cancellationToken);
            // Cached day keys are invalidated by UTC timestamps.
            if (zone == TimeZoneInfo.Utc &&
                _cache.GetActiveBookStatisticByDay(request.AppUserId, request.Day) is { } cached)
            {
                return cached;
            }

            // Bound the query first, then match the exact date even when DST skips midnight.
            var day = DateOnly.FromDateTime(request.Day);
            var midnight = DateTime.SpecifyKind(request.Day.Date, DateTimeKind.Utc);
            var start = day == DateOnly.MinValue ? midnight : midnight.AddDays(-1);
            var end = day >= DateOnly.MaxValue.AddDays(-1)
                ? DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc)
                : midnight.AddDays(2);
            var events = await _efDbContext.ReadingEvents.AsNoTracking()
                .Where(e => e.UserId == request.AppUserId && e.Timestamp >= start && e.Timestamp < end)
                .ToListAsync(cancellationToken);
            var progress = events.Where(e => ReadingDays.Local(e.Timestamp, zone) == day)
                .GroupBy(e => e.BookId).ToDictionary(g => g.Key,
                g => g.Sum(e => e.ProgressDelta ?? 0) * 100);
            var bookIds = progress.Keys.ToArray();
            var books = await _efDbContext.Books.Where(b => bookIds.Contains(b.Id))
                .Select(b => new { b.Id, b.Title }).ToDictionaryAsync(b => b.Id, cancellationToken);
            var activeBooksStatisticByDay = progress.Select(total =>
            {
                books.TryGetValue(total.Key, out var book);
                return new ActiveBookStatisticByDay
                {
                    BookId = book?.Id,
                    BookTitle = book?.Title,
                    Progress = total.Value
                };
            }).ToArray();

            if (zone == TimeZoneInfo.Utc)
            {
                _cache.AddActiveBookStatisticByDay(request.AppUserId, request.Day, activeBooksStatisticByDay);
            }

            return activeBooksStatisticByDay;
        }
    }
}
