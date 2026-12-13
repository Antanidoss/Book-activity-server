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

internal sealed class GetPostHandler(IDbContext db) : IRequestHandler<GetPost, FeedItem>
{
    public async Task<FeedItem> Handle(GetPost request, CancellationToken ct)
    {
        var snapshot = await db.Posts.AsNoTracking()
            .Where(p => p.Id == request.Id)
            .Select(p => new
            {
                p.TimeOfUpdate,
                Item = new FeedItem(FeedItemTypes.Post, p.Id, p.UserId, p.User.UserName, p.Content,
                p.TimeOfCreation, null, null, false, false, null)
            })
            .SingleOrDefaultAsync(ct);
        if (snapshot == null)
            return null;
        var item = snapshot.Item;
        await FeedPresentation.PopulateAsync(db, new[] { item }, ct);
        item.Version = EditPost.VersionOf(snapshot.TimeOfUpdate);
        return item;
    }
}
