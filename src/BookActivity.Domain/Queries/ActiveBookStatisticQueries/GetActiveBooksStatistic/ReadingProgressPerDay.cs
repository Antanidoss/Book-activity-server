using System;
using System.Collections.Generic;

namespace BookActivity.Domain.Queries.ActiveBookStatisticQueries.GetActiveBooksStatistic
{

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
}
