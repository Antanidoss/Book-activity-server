using BookActivity.Domain.Cache;
using BookActivity.Domain.Constants;
using BookActivity.Domain.Events.ActiveBookEvent;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Specifications.BookSpecs;
using BookActivity.Domain.Specifications.EventSpecs;
using MediatR;
using MongoDB.Driver;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Queries.ActiveBookStatisticQueries.GetActiveBooksStatisticByDay
{
    internal sealed class GetActiveBooksStatisticByDayQueryHandler : IRequestHandler<GetActiveBooksStatisticByDayQuery, IEnumerable<ActiveBookStatisticByDay>>
    {
        private readonly ActiveBookStatisticCache _cache;
        private readonly IMongoDatabase _mongoDbContext;
        private readonly IDbContext _efDbContext;

        public GetActiveBooksStatisticByDayQueryHandler(ActiveBookStatisticCache cache, IMongoDatabase mongoDbContext, IDbContext efDbContext)
        {
            _cache = cache;
            _mongoDbContext = mongoDbContext;
            _efDbContext = efDbContext;
        }

        public async Task<IEnumerable<ActiveBookStatisticByDay>> Handle(GetActiveBooksStatisticByDayQuery request, CancellationToken cancellationToken)
        {
            var activeBooksStatisticByDay = _cache.GetActiveBookStatisticByDay(request.AppUserId, request.Day);
            if (activeBooksStatisticByDay != null)
                return activeBooksStatisticByDay;

            var specification = new EventByUserIdSpec<UpdateActiveBookEvent>(request.AppUserId) & new EventByDateCreateSpec<UpdateActiveBookEvent>(request.Day);

            var events = await MongoDB.Driver.Linq.MongoQueryable.ToListAsync(
                _mongoDbContext.GetCollection<UpdateActiveBookEvent>(EventMessageTypeConstants.UpdateActiveBook)
                    .AsQueryable().Where(specification), cancellationToken);
            var totals = events.GroupBy(e => e.BookId).ToDictionary(g => g.Key, g => g.Sum(e => e.CountPagesRead));
            var progress = events.GroupBy(e => e.BookId).ToDictionary(g => g.Key, g => g.Sum(e => e.ProgressDelta ?? 0) * 100);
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
