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

internal sealed class MarkFeedViewsHandler(IDbContext db) : IRequestHandler<MarkFeedViews, bool>
{
    public async Task<bool> Handle(MarkFeedViews request, CancellationToken ct)
    {
        if (!new MarkFeedViewsValidation().Validate(request).IsValid)
            return false;

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.AcquireLockAsync($"feed-views:{request.UserId}", ct);
        var ids = request.Items.Select(item => item.Id).Distinct().ToArray();
        var posts = await db.Posts.Where(p => ids.Contains(p.Id) && p.UserId != request.UserId)
            .Select(p => p.Id).ToArrayAsync(ct);
        var reviews = await db.BookOpinions.Where(p => ids.Contains(p.Id) && p.UserId != request.UserId)
            .Select(p => p.Id).ToArrayAsync(ct);
        var quotes = await db.BookNotes.Where(p => p.IsQuote &&
                ids.Contains(p.Id) && p.ActiveBook.UserId != request.UserId)
            .Select(p => p.Id).ToArrayAsync(ct);
        var valid = posts.Select(id => (FeedItemTypes.Post, id))
            .Concat(reviews.Select(id => (FeedItemTypes.Review, id)))
            .Concat(quotes.Select(id => (FeedItemTypes.Quote, id))).ToHashSet();
        var existing = await db.FeedViews.Where(v => v.UserId == request.UserId && ids.Contains(v.ItemId))
            .ToListAsync(ct);
        var keys = existing.Select(v => (v.ItemType, v.ItemId)).ToHashSet();

        foreach (var item in request.Items)
            if (valid.Contains((item.Type, item.Id)) && keys.Add((item.Type, item.Id)))
                db.FeedViews.Add(new FeedView { UserId = request.UserId, ItemType = item.Type, ItemId = item.Id });

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return true;
    }
}
