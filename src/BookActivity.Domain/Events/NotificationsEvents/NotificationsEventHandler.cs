using BookActivity.Domain.Events.ActiveBookEvent;
using BookActivity.Domain.Events.AppUserEvents;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using BookActivity.Domain.Models.SendNotificationModels;
using BookActivity.Domain.Specifications.AppUserSpecs;
using MediatR;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Events.NotificationsEvents
{
    public sealed class NotificationsEventHandler :
        INotificationHandler<AddActiveBookEvent>,
        INotificationHandler<SubscribeAppUserEvent>
    {

        private readonly IDbContext _dbContext;

        public NotificationsEventHandler(IDbContext dbContext)
        {
            _dbContext = dbContext;
        }

        public async Task Handle(AddActiveBookEvent notification, CancellationToken cancellationToken)
        {
            AppUserByIdSpec userByIdSpec = new(notification.UserId.Value);
            var user = await _dbContext.Users
                .Where(userByIdSpec)
                .Include(u => u.Subscribers)
                .Select(u => new { u.Id, u.AvatarImage, u.Subscribers, u.UserName })
                .FirstAsync(cancellationToken);

            string notificationMessage = $"{user.UserName} has made the book id \"{notification.BookId}\" active";

            foreach (var followedUser in user.Subscribers)
            {
                Notification userNotification = new(notificationMessage, followedUser.UserIdWhoSubscribed, user.Id)
                {
                    Id = Guid.NewGuid()
                };
                await _dbContext.Notifications.AddAsync(userNotification, cancellationToken);

                _dbContext.OutboxMessages.Add(OutboxMessage.Create(new NotificationModel(
                        userNotification.Id,
                        followedUser.UserIdWhoSubscribed,
                        notificationMessage,
                        followedUser.SubscribedUserId,
                        user.AvatarImage == null ? null : Convert.ToBase64String(user.AvatarImage)
                    )));
            }

        }

        public async Task Handle(SubscribeAppUserEvent notification, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string notificationMessage = $"{notification.UserNameWhoSubscribed} has subscribed to you";

            Notification userNotification = new(notificationMessage, notification.SubscribedUserId,
                notification.UserIdWhoSubscribed)
            {
                Id = Guid.NewGuid()
            };
            await _dbContext.Notifications.AddAsync(userNotification, cancellationToken);

            AppUserByIdSpec userByIdSpec = new(notification.UserIdWhoSubscribed);
            var avatarImage = await _dbContext.Users.Where(userByIdSpec)
                .Select(u => u.AvatarImage).FirstAsync(cancellationToken);

            _dbContext.OutboxMessages.Add(OutboxMessage.Create(new NotificationModel(
                       userNotification.Id,
                       notification.SubscribedUserId,
                       notificationMessage,
                       notification.UserIdWhoSubscribed,
                       avatarImage == null ? null : Convert.ToBase64String(avatarImage)
                   )));

        }
    }
}
