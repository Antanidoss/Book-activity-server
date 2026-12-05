using System;
using System.Collections.Generic;

namespace BookActivity.Domain.Queries.ActiveBookStatisticQueries.GetActiveBooksStatistic
{
    public sealed class ActiveBooksStatistic
    {
        public IEnumerable<BookReadingStatistic> Books { get; set; } = Array.Empty<BookReadingStatistic>();
        public IEnumerable<NumberOfPagesReadPerDay> ReadingCalendar
        {
            get; set;
        }
        public float AveragePagesReadPerDay
        {
            get; set;
        }
        public float AveragePagesReadPerWeek
        {
            get; set;
        }
        public float AveragePagesReadPerMouth
        {
            get; set;
        }
        public int NumberPagesReadPerYear
        {
            get; set;
        }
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
