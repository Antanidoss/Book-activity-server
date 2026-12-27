using BookActivity.Domain.Queries.ActiveBookStatisticQueries.GetActiveBooksStatisticByDay;
using Microsoft.Extensions.Caching.Memory;
using System;
using System.Collections.Generic;

namespace BookActivity.Domain.Cache
{
    internal sealed class ActiveBookStatisticCache
    {
        private readonly IMemoryCache _cache;

        public ActiveBookStatisticCache(IMemoryCache cache)
        {
            _cache = cache;
        }

        public void AddActiveBookStatisticByDay(Guid userId, DateTime date,
            IEnumerable<ActiveBookStatisticByDay> activeBookStatisticByDays)
        {
            var key = GetActiveBookStatisticByDayCacheKey(userId, date);
            _cache.Set(key, activeBookStatisticByDays, TimeSpan.FromSeconds(30));
        }

        public IEnumerable<ActiveBookStatisticByDay> GetActiveBookStatisticByDay(Guid userId, DateTime date)
        {
            var key = GetActiveBookStatisticByDayCacheKey(userId, date);
            _cache.TryGetValue(key, out IEnumerable<ActiveBookStatisticByDay> statistic);

            return statistic;
        }

        public void RemoveActiveBookStatisticByDay(Guid userId, DateTime date)
        {
            var key = GetActiveBookStatisticByDayCacheKey(userId, date);
            _cache.Remove(key);
        }

        private static (Guid, DateOnly) GetActiveBookStatisticByDayCacheKey(Guid userId, DateTime date)
        {
            return (userId, DateOnly.FromDateTime(date));
        }
    }
}
