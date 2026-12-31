using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Cache;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;

namespace BookActivity.Domain.Queries;

internal sealed class GetBookCoverHandler(IDbContext db, CatalogCache cache) : IRequestHandler<GetBookCover, BookCover>
{
    public Task<BookCover> Handle(GetBookCover request, CancellationToken ct) =>
        request.ThumbnailVersion == null
            ? LoadAsync(request, ct)
            : cache.GetForUserAsync(CatalogPart.Thumbnail, request.Id, request.ThumbnailVersion,
                TimeSpan.FromMinutes(30), () => LoadAsync(request, ct), ct);

    private async Task<BookCover> LoadAsync(GetBookCover request, CancellationToken ct)
    {
        var book = await db.Books.Where(b => b.Id == request.Id)
            .Select(b => new { b.ImageData, b.TimeOfCreation, b.TimeOfUpdate })
            .SingleOrDefaultAsync(ct);
        if (book?.ImageData is not { Length: > 0 })
        {
            return null;
        }

        using var codec = SKCodec.Create(new MemoryStream(book.ImageData, writable: false));
        var type = codec?.EncodedFormat switch
        {
            SKEncodedImageFormat.Jpeg => "image/jpeg",
            SKEncodedImageFormat.Png => "image/png",
            SKEncodedImageFormat.Gif => "image/gif",
            SKEncodedImageFormat.Webp => "image/webp",
            SKEncodedImageFormat.Bmp => "image/bmp",
            _ => null
        };

        if (type == null)
        {
            return null;
        }

        var version = BookCover.VersionOf(book.TimeOfCreation, book.TimeOfUpdate);
        if (request.ThumbnailVersion == null)
        {
            return new BookCover(book.ImageData, type, version);
        }

        if (request.ThumbnailVersion != version)
        {
            return null;
        }

        var data = CoverThumbnail.Encode(codec, 300, 88);

        return data == null ? null : new BookCover(data, "image/webp", version);
    }
}
