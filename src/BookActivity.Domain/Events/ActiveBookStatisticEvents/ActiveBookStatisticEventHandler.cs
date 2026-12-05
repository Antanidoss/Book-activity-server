using BookActivity.Domain.Cache;
using BookActivity.Domain.Constants;
using BookActivity.Domain.Events.ActiveBookEvent;
using MediatR;
using BookActivity.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Events.ActiveBookStatisticEvents
{
    internal sealed class ActiveBookStatisticEventHandler :
        INotificationHandler<AddActiveBookEvent>,
        INotificationHandler<UpdateActiveBookEvent>,
        INotificationHandler<RemoveActiveBookEvent>
    {
        private readonly ActiveBookStatisticCache _cache;
        private readonly IDbContext _db;

        public ActiveBookStatisticEventHandler(ActiveBookStatisticCache cache, IDbContext db)
        {
            _cache = cache;
            _db = db;
        }

        public Task Handle(AddActiveBookEvent notification, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            _cache.RemoveActiveBookStatistic(notification.UserId.Value);
            _cache.RemoveActiveBookStatisticByDay(notification.UserId.Value, notification.Timestamp.Date);

            return Task.CompletedTask;
        }

        public Task Handle(UpdateActiveBookEvent notification, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            _cache.RemoveActiveBookStatistic(notification.UserId.Value);
            _cache.RemoveActiveBookStatisticByDay(notification.UserId.Value, notification.Timestamp.Date);

            return Task.CompletedTask;
        }

        public async Task Handle(RemoveActiveBookEvent notification, CancellationToken cancellationToken)
        {
            var updateActiveBookEvents = await _db.ReadingEvents
                .Where(r => r.ActiveBookId == notification.AggregateId)
                .ToArrayAsync(cancellationToken);

            _cache.RemoveActiveBookStatistic(notification.UserId.Value);

            foreach (var updateEvent in updateActiveBookEvents)
                _cache.RemoveActiveBookStatisticByDay(notification.UserId.Value, updateEvent.Timestamp.Date);

        }
    }
}
