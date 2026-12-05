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

internal sealed class DeletePostHandler(IDbContext db) : IRequestHandler<DeletePost, bool>
{
    public async Task<bool> Handle(DeletePost request, CancellationToken ct)
    {
        var post = await db.Posts.SingleOrDefaultAsync(p => p.Id == request.Id && p.UserId == request.UserId, ct);
        if (post == null)
            return false;

        db.Posts.Remove(post);
        await db.SaveChangesAsync(ct);

        return true;
    }
}
