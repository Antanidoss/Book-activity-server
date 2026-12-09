using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.Feed;

internal sealed class GetPostsHandler(IDbContext db) : IRequestHandler<GetPosts, IReadOnlyList<FeedItem>>
{
    public async Task<IReadOnlyList<FeedItem>> Handle(GetPosts request, CancellationToken ct)
    {
        new GetPostsValidation().ValidateAndThrow(request);

        var items = await db.Posts.AsNoTracking()
            .Where(p => p.UserId == request.UserId &&
                (!request.Before.HasValue || p.TimeOfCreation < request.Before ||
                 (p.TimeOfCreation == request.Before && p.Id.CompareTo(request.AfterId.Value) > 0)))
            .OrderByDescending(p => p.TimeOfCreation)
            .ThenBy(p => p.Id)
            .Take(20)
            .Select(p => new FeedItem(FeedItemTypes.Post, p.Id, p.UserId, p.User.UserName, p.Preview ?? p.Content,
                p.TimeOfCreation, null, null, false, false, null))
            .ToListAsync(ct);
        return await FeedPresentation.PopulateAsync(db, items, ct);
    }
}
