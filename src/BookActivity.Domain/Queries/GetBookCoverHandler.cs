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
    private const int ThumbnailWidth = 300;
    private const int MaxDecodedPixels = 12_000_000;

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

        return Thumbnail(codec, version);
    }

    private static BookCover Thumbnail(SKCodec codec, string version)
    {
        // Let the browser handle originals that require EXIF rotation or mirroring.
        if (codec.EncodedOrigin != SKEncodedOrigin.TopLeft)
        {
            return null;
        }

        var info = codec.Info;
        var width = Math.Min(info.Width, ThumbnailWidth);
        var height = Math.Max(1, (int)Math.Round((double)info.Height * width / info.Width));
        var scale = (float)width / info.Width;
        if (codec.EncodedFormat == SKEncodedImageFormat.Jpeg)
        {
            // JPEG decodes in eighths. Round up so thin lettering never needs upscaling.
            scale = MathF.Ceiling(scale * 8) / 8;
        }

        var size = codec.GetScaledDimensions(scale);
        if (height > 1200 || (long)size.Width * size.Height > MaxDecodedPixels)
        {
            return null;
        }

        using var decoded = new SKBitmap(size.Width, size.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        if (codec.GetPixels(decoded.Info, decoded.GetPixels()) != SKCodecResult.Success)
        {
            return null;
        }

        var target = new SKSizeI(width, height);
        using var scaled = size == target
            ? null
            : decoded.Resize(target, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        var thumbnail = size == target ? decoded : scaled;
        using var data = thumbnail?.Encode(SKEncodedImageFormat.Webp, 88);

        return data == null ? null : new BookCover(data.ToArray(), "image/webp", version);
    }
}
