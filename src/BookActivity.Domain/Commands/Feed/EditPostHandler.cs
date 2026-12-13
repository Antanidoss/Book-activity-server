using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.Feed;

internal sealed class EditPostHandler(IDbContext db) : IRequestHandler<EditPost, PostError?>
{
    public async Task<PostError?> Handle(EditPost request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.AcquireLockAsync($"post:{request.Id}", ct);
        var post = await db.Posts
            .SingleOrDefaultAsync(p => p.Id == request.Id && p.UserId == request.Draft.UserId, ct);
        if (post == null)
            return null;

        if (EditPost.VersionOf(post.TimeOfUpdate) != request.Version)
            return PostError.StaleVersion;

        await db.Entry(post).Collection(p => p.Images).LoadAsync(ct);
        await db.Entry(post).Collection(p => p.Books).LoadAsync(ct);
        var (draft, error) = await CreatePostHandler.PrepareAsync(db, request.Draft, post, request.ImageOrder, ct);
        if (error != PostError.None)
            return error;

        post.TimeOfUpdate = System.DateTime.UtcNow;
        post.Title = draft.Title;
        post.Preview = draft.Preview;
        post.Content = draft.Content;
        if (request.RemoveCover || request.Draft.Cover != null)
        {
            post.CoverData = draft.CoverData;
            post.CoverContentType = draft.CoverContentType;
        }

        var books = draft.Books.Select(b => b.BookId).ToHashSet();
        foreach (var link in post.Books.ToArray())
        {
            if (!books.Remove(link.BookId))
                db.PostBooks.Remove(link);
        }

        foreach (var id in books)
            post.Books.Add(new PostBook { PostId = post.Id, BookId = id });

        var images = draft.Images.ToDictionary(i => i.Position);
        foreach (var image in post.Images.ToArray())
        {
            if (images.Remove(image.Position, out var replacement))
            {
                image.Data = replacement.Data;
                image.ContentType = replacement.ContentType;
            }
            else
                db.PostImages.Remove(image);
        }

        foreach (var image in images.Values)
            post.Images.Add(image);

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return PostError.None;
    }
}
