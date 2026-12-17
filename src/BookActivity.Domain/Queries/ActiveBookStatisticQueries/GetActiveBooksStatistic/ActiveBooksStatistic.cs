using System;
using System.Collections.Generic;

namespace BookActivity.Domain.Queries.ActiveBookStatisticQueries.GetActiveBooksStatistic
{
    public sealed class ActiveBooksStatistic
    {
        public DateOnly Today
        {
            get; set;
        }

        public IEnumerable<BookReadingStatistic> Books { get; set; } = Array.Empty<BookReadingStatistic>();
        public IEnumerable<ReadingProgressPerDay> ReadingProgressCalendar
        {
            get; set;
        }
        public double AverageProgressPerDay
        {
            get; set;
        }
        public double AverageProgressPerWeek
        {
            get; set;
        }
        public double AverageProgressPerMonth
        {
            get; set;
        }
        public double ProgressPerYear
        {
            get; set;
        }
    }
}
