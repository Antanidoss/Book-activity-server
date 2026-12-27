using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;

namespace BookActivity.Domain.Queries.UserNotifications;

internal sealed class GetNotificationAvatarHandler(IDbContext db)
    : IRequestHandler<GetNotificationAvatar, NotificationAvatar>
{
    public async Task<NotificationAvatar> Handle(GetNotificationAvatar request, CancellationToken ct)
    {
        var data = await db.Notifications
            .Where(n => n.ToUserId == request.RecipientId && n.FromUserId == request.SenderId)
            .Select(n => n.FromUser.AvatarImage)
            .FirstOrDefaultAsync(ct);
        if (data is not { Length: > 0 })
        {
            return null;
        }

        using var codec = SKCodec.Create(new MemoryStream(data, writable: false));
        var type = codec?.EncodedFormat switch
        {
            SKEncodedImageFormat.Png => "image/png",
            SKEncodedImageFormat.Jpeg => "image/jpeg",
            _ => null
        };

        return type == null ? null : new(data, type, Convert.ToHexString(SHA256.HashData(data)));
    }
}
