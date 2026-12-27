using System;
using MediatR;

namespace BookActivity.Domain.Queries.UserNotifications;

public sealed record GetNotificationInbox(Guid UserId, int Skip, int Take) : IRequest<NotificationInbox>;
