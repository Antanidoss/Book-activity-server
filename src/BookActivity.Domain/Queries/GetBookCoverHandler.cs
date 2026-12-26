using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;

namespace BookActivity.Domain.Queries;

internal sealed class GetBookCoverHandler(IDbContext db) : IRequestHandler<GetBookCover, BookCover>
{
    public async Task<BookCover> Handle(GetBookCover request, CancellationToken ct)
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

        return type == null ? null : new BookCover(book.ImageData, type,
            BookCover.VersionOf(book.TimeOfCreation, book.TimeOfUpdate));
    }
}
