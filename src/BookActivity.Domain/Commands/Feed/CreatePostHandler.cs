using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.EntityFrameworkCore;
using StbImageNext.Decoders;

namespace BookActivity.Domain.Commands.Feed;

internal sealed class CreatePostHandler(IDbContext db) : IRequestHandler<CreatePost, bool>
{
    public async Task<bool> Handle(CreatePost request, CancellationToken ct)
    {
        if (!new CreatePostValidation().Validate(request).IsValid)
            return false;

        if (request.BookIds?.Length > 20)
            return false;

        var ids = (request.BookIds ?? Array.Empty<Guid>()).Distinct().ToArray();
        if (ids.Length > 20 || ids.Contains(Guid.Empty) || await db.Books.CountAsync(b => ids.Contains(b.Id), ct) != ids.Length)
            return false;

        var post = new Post
        {
            UserId = request.UserId,
            Title = request.Title.Trim(),
            Preview = request.Preview.Trim(),
            Content = request.Content,
            CoverIndex = request.CoverIndex
        };

        for (var i = 0; i < (request.Images?.Length ?? 0); i++)
        {
            var file = request.Images[i];
            await using var stream = file.OpenReadStream();
            var data = new byte[checked((int)file.Length)];
            await stream.ReadExactlyAsync(data, ct);
            var contentType = GetImageType(data);
            if (contentType == null)
                return false;

            post.Images.Add(new PostImage { Position = i, ContentType = contentType, Data = data });
        }

        foreach (var id in ids)
            post.Books.Add(new PostBook { PostId = post.Id, BookId = id });
        db.Posts.Add(post);
        await db.SaveChangesAsync(ct);

        return true;
    }

    private static string GetImageType(byte[] data)
    {
        const long maxPixels = 24_000_000;
        using var stream = new MemoryStream(data, writable: false);
        try
        {
            var png = PngDecoder.Test(stream);
            if (!png && !JpgDecoder.Test(stream))
                return null;

            var info = png ? PngDecoder.Info(stream) : JpgDecoder.Info(stream);
            if (info.Width <= 0 || info.Height <= 0 || (long)info.Width * info.Height > maxPixels)
                return null;

            stream.Position = 0;
            _ = png ? PngDecoder.Decode(stream) : JpgDecoder.Decode(stream);
            return png ? "image/png" : "image/jpeg";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The decoder reports malformed image data with several exception types.
            return null;
        }
    }
}
