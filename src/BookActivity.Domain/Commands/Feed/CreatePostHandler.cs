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

        if (request.BookId.HasValue && !await db.Books.AnyAsync(b => b.Id == request.BookId, ct))
            return false;

        db.Posts.Add(new Post { UserId = request.UserId, Content = request.Content, BookId = request.BookId });
        await db.SaveChangesAsync(ct);

        return true;
    }
}
