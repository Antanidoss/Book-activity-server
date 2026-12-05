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

    public class ReadingProgressPerDay
    {
        public double Progress
        {
            get; set;
        }
        public string Date
        {
            get; set;
        }
    }

    public class NumberOfPagesReadPerDay
    {
        public int CountPagesRead
        {
            get; set;
        }
        public string Date
        {
            get; set;
        }
    }
}
