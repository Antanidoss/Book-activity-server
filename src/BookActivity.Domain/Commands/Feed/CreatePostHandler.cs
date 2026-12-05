using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.Feed;

internal sealed class CreatePostHandler(IDbContext db) : IRequestHandler<CreatePost, bool>
{
    public async Task<bool> Handle(CreatePost request, CancellationToken ct)
    {
        if (!new CreatePostValidation().Validate(request).IsValid)
            return false;

        if (request.BookIds?.Length > 20)
            return false;

        var ids = (request.BookIds ?? Array.Empty<Guid>())
            .Concat(request.BookId.HasValue ? new[] { request.BookId.Value } : Array.Empty<Guid>()).Distinct().ToArray();
        if (ids.Length > 20 || ids.Contains(Guid.Empty) || await db.Books.CountAsync(b => ids.Contains(b.Id), ct) != ids.Length)
            return false;

        var post = new Post { UserId = request.UserId, Content = request.Content, BookId = ids.Length > 0 ? ids[0] : null };
        foreach (var id in ids.Skip(1))
            post.Books.Add(new PostBook { PostId = post.Id, BookId = id });
        db.Posts.Add(post);
        await db.SaveChangesAsync(ct);

        return true;
    }
}
