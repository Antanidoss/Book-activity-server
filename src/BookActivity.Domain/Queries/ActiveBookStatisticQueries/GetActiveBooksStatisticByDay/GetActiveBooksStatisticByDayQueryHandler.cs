using BookActivity.Domain.Cache;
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
            var activeBooksStatisticByDay = _cache.GetActiveBookStatisticByDay(request.AppUserId, request.Day);
            if (activeBooksStatisticByDay != null)
                return activeBooksStatisticByDay;

            var start = DateTime.SpecifyKind(request.Day.Date, DateTimeKind.Utc);
            var end = start.AddDays(1);
            var events = await _efDbContext.ReadingEvents.AsNoTracking()
                .Where(e => e.UserId == request.AppUserId && e.Timestamp >= start && e.Timestamp < end)
                .ToListAsync(cancellationToken);
            var totals = events.GroupBy(e => e.BookId).ToDictionary(g => g.Key, g => g.Sum(e => e.CountPagesRead));
            var progress = events.GroupBy(e => e.BookId).ToDictionary(g => g.Key,
                g => g.Sum(e => e.ProgressDelta ?? 0) * 100);
            var bookIds = totals.Keys.ToArray();
            var books = await _efDbContext.Books.Where(b => bookIds.Contains(b.Id))
                .Select(b => new { b.Id, b.Title }).ToDictionaryAsync(b => b.Id, cancellationToken);
            activeBooksStatisticByDay = totals.Select(total =>
            {
                books.TryGetValue(total.Key, out var book);
                return new ActiveBookStatisticByDay
                {
                    BookId = book?.Id,
                    BookTitle = book?.Title,
                    CountPagesRead = total.Value,
                    Progress = progress[total.Key]
                };
            }).ToArray();

            _cache.AddActiveBookStatisticByDay(request.AppUserId, request.Day, activeBooksStatisticByDay);

            return activeBooksStatisticByDay;
        }
    }
}
