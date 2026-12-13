using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using BookActivity.Domain.Models.SendNotificationModels;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json;

namespace BookActivity.Domain.Events.NotificationsEvents;

internal static class SocialNotifications
{
    public static async Task AddAsync(IDbContext db, Guid actorId, IEnumerable<(Guid UserId, string Kind)> recipients,
        string comment, Guid? postId, Guid? commentId, CancellationToken ct)
    {
        var targets = recipients.Where(r => r.UserId != actorId).GroupBy(r => r.UserId).Select(g => g.First()).ToArray();
        if (targets.Length == 0)
            return;

        var actor = await db.Users.Where(u => u.Id == actorId)
            .Select(u => new { u.UserName, u.AvatarImage }).SingleAsync(ct);
        foreach (var target in targets)
        {
            var description = "social:" + JsonConvert.SerializeObject(new
            {
                kind = target.Kind,
                name = actor.UserName,
                text = comment,
                postId,
                commentId
            });
            var notification = new Notification(description, target.UserId, actorId) { Id = Guid.NewGuid() };
            db.Notifications.Add(notification);
            db.OutboxMessages.Add(OutboxMessage.Create(new NotificationModel(notification.Id, target.UserId,
                description, actorId, actor.AvatarImage == null ? null : Convert.ToBase64String(actor.AvatarImage))));
        }
    }
}
