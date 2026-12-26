using BookActivity.Domain.Queries.ActiveBookStatisticQueries.GetActiveBooksStatistic;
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

        public void AddActiveBookStatistic(Guid userId, ActiveBooksStatistic statistic, bool calendarOnly)
        {
            var key = GetActiveBookStatisticCacheKey(userId, calendarOnly);
            _cache.Set(key, statistic, TimeSpan.FromSeconds(30));
        }

        public void AddActiveBookStatisticByDay(Guid userId, DateTime date,
            IEnumerable<ActiveBookStatisticByDay> activeBookStatisticByDays)
        {
            var key = GetActiveBookStatisticByDayCacheKey(userId, date);
            _cache.Set(key, activeBookStatisticByDays, TimeSpan.FromSeconds(30));
        }

        public ActiveBooksStatistic GetActiveBookStatistic(Guid userId, bool calendarOnly)
        {
            var key = GetActiveBookStatisticCacheKey(userId, calendarOnly);
            _cache.TryGetValue(key, out ActiveBooksStatistic statistic);

            return statistic;
        }

        public IEnumerable<ActiveBookStatisticByDay> GetActiveBookStatisticByDay(Guid userId, DateTime date)
        {
            var key = GetActiveBookStatisticByDayCacheKey(userId, date);
            _cache.TryGetValue(key, out IEnumerable<ActiveBookStatisticByDay> statistic);

            return statistic;
        }

        public void RemoveActiveBookStatistic(Guid userId)
        {
            _cache.Remove(GetActiveBookStatisticCacheKey(userId, true));
            _cache.Remove(GetActiveBookStatisticCacheKey(userId, false));
        }

        public void RemoveActiveBookStatisticByDay(Guid userId, DateTime date)
        {
            var key = GetActiveBookStatisticByDayCacheKey(userId, date);
            _cache.Remove(key);
        }

        private static string GetActiveBookStatisticCacheKey(Guid userId, bool calendarOnly)
        {
            return $"ActiveBookStatistic_{userId}_{calendarOnly}";
        }

        private static (Guid, DateOnly) GetActiveBookStatisticByDayCacheKey(Guid userId, DateTime date)
        {
            return (userId, DateOnly.FromDateTime(date));
        }
    }
}
