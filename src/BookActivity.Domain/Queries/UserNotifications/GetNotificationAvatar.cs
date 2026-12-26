using System;
using MediatR;

namespace BookActivity.Domain.Queries.UserNotifications;

public sealed record GetNotificationAvatar(Guid RecipientId, Guid SenderId) : IRequest<NotificationAvatar>;
