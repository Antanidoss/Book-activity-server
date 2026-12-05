using System;
using System.Collections.Generic;

namespace BookActivity.Domain.Queries.ActiveBookStatisticQueries.GetActiveBooksStatistic
{

    public class BookReadingStatistic
    {
        public Guid BookId
        {
            get; set;
        }
        public string BookTitle
        {
            get; set;
        }
        public double Progress
        {
            get; set;
        }
        public double ReadingPercentage
        {
            get; set;
        }
        public Guid ActiveBookId
        {
            get; set;
        }
        public IEnumerable<ReadingProgressPerDay> DailyProgress { get; set; } = Array.Empty<ReadingProgressPerDay>();
        public int CountPagesRead
        {
            get; set;
        }
        public int ActiveDays
        {
            get; set;
        }
    }
}
