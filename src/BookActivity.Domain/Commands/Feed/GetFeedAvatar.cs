using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Commands.AppUserCommands;
using BookActivity.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;

namespace BookActivity.Domain.Commands.Feed;

public sealed record GetFeedAvatar(Guid UserId, string Version) : IRequest<FeedAvatar>;

public sealed record FeedAvatar(byte[] Data, string ContentType);

internal sealed class GetFeedAvatarHandler(IDbContext db) : IRequestHandler<GetFeedAvatar, FeedAvatar>
{
    public async Task<FeedAvatar> Handle(GetFeedAvatar request, CancellationToken ct)
    {
        if (request.Version?.Length != 64)
        {
            return null;
        }

        var reviews = FeedPresentation.Reviews(db);
        var data = await db.Users
            .Where(u => u.Id == request.UserId && u.AvatarImage != null &&
                u.AvatarImage.Length >= 1 && u.AvatarImage.Length <= AppUserCommand.MaxAvatarBytes)
            .Where(u => db.Posts.Any(p => p.UserId == u.Id) ||
                reviews.Any(o => o.UserId == u.Id) ||
                db.PostComments.Any(c => c.UserId == u.Id) ||
                db.BookNotes.Any(n => n.IsQuote && n.ActiveBook.UserId == u.Id))
            .Select(u => u.AvatarImage)
            .SingleOrDefaultAsync(ct);
        if (data == null || request.Version != Convert.ToHexString(SHA256.HashData(data)))
        {
            return null;
        }

        using var codec = SKCodec.Create(new MemoryStream(data, writable: false));
        if (data.Length > AvatarThumbnail.MaxStoredBytes)
        {
            return codec?.EncodedFormat is SKEncodedImageFormat.Png or SKEncodedImageFormat.Jpeg &&
                AvatarThumbnail.TryCreate(codec, out var thumbnail)
                ? new FeedAvatar(thumbnail, "image/png")
                : null;
        }

        return codec?.EncodedFormat switch
        {
            SKEncodedImageFormat.Png => new FeedAvatar(data, "image/png"),
            SKEncodedImageFormat.Jpeg => new FeedAvatar(data, "image/jpeg"),
            _ => null
        };
    }
}
