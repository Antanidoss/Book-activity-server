using System;
using System.Collections.Generic;

namespace BookActivity.Domain.Queries.ActiveBookStatisticQueries.GetActiveBooksStatistic
{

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
