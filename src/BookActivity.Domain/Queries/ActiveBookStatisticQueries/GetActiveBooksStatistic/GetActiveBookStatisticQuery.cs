using System;

namespace BookActivity.Domain.Queries.ActiveBookStatisticQueries.GetActiveBooksStatistic
{
    public sealed class GetActiveBookStatisticQuery : Query<ActiveBooksStatistic>
    {
        public Guid AppUserId
        {
            get; set;
        }

        public bool CalendarOnly
        {
            get;
        }

        public GetActiveBookStatisticQuery(Guid appUserId, bool calendarOnly = false)
        {
            AppUserId = appUserId;
            CalendarOnly = calendarOnly;
        }
    }
}
