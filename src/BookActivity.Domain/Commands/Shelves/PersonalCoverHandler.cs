using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Commands.Feed;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.Shelves;

internal sealed class PersonalCoverHandler(IDbContext db) :
    IRequestHandler<GetPersonalCover, PersonalBookCover>,
    IRequestHandler<ChangePersonalCover, PostError?>
{
    public Task<PersonalBookCover> Handle(GetPersonalCover request, CancellationToken ct) =>
        db.PersonalBookCovers.AsNoTracking().SingleOrDefaultAsync(c =>
            c.UserId == request.UserId && c.BookId == request.BookId && c.Version == request.Version, ct);

    public async Task<PostError?> Handle(ChangePersonalCover request, CancellationToken ct)
    {
        var userId = request.UserId;
        var bookId = request.BookId;
        var books = LibraryPlans.BookIds(db, userId);
        PostImage image = null;
        if (!request.Remove)
        {
            if (!await books.ContainsAsync(bookId, ct))
            {
                return null;
            }

            var result = await PostImageReader.ReadAsync(request.Image, true, ct);
            if (result.Error != PostError.None)
            {
                return result.Error;
            }

            image = result.Image;
        }

        // The last shelf can disappear while the image is being processed.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LibraryPlans.LockCoversAsync(db, userId, ct);
        if (!await books.ContainsAsync(bookId, ct))
        {
            return null;
        }

        await db.PersonalBookCovers.Where(c => c.UserId == userId && c.BookId == bookId).ExecuteDeleteAsync(ct);
        if (image != null)
        {
            db.PersonalBookCovers.Add(new PersonalBookCover
            {
                UserId = userId,
                BookId = bookId,
                Version = Guid.NewGuid(),
                Data = image.Data,
                ContentType = image.ContentType
            });
            await db.SaveChangesAsync(ct);
        }

        await transaction.CommitAsync(ct);

        return PostError.None;
    }
}
