using Antanidoss.Specification.Abstract;
using BookActivity.Domain.Core;
using MongoDB.Driver.Linq;
using System;
using System.Linq.Expressions;

namespace BookActivity.Domain.Specifications.EventSpecs
{
    public sealed class EventByDateCreateSpec<TEvent> : Specification<TEvent> where TEvent : Event
    {
        private readonly DateTime _dateCreated;

        public EventByDateCreateSpec(DateTime dateCreated)
        {
            _dateCreated = dateCreated;
        }

        public override Expression<Func<TEvent, bool>> ToExpression()
        {
            var start = DateTime.SpecifyKind(_dateCreated.Date, DateTimeKind.Utc);
            var end = start.AddDays(1);
            return e => e.Timestamp >= start && e.Timestamp < end;
        }
    }
}
