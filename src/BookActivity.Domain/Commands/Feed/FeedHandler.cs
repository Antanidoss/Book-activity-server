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

internal sealed class FeedHandler(IDbContext db) : IRequestHandler<GetFeed, IReadOnlyList<FeedItem>>
{

    public async Task<IReadOnlyList<FeedItem>> Handle(GetFeed request, CancellationToken ct)
    {
        var excluded = request.Exclude ?? Array.Empty<ViewInput>();
        var excludedPosts = excluded.Where(x => x?.Type == FeedItemTypes.Post).Select(x => x.Id).ToArray();
        var excludedReviews = excluded.Where(x => x?.Type == FeedItemTypes.Review).Select(x => x.Id).ToArray();
        var excludedQuotes = excluded.Where(x => x?.Type == FeedItemTypes.Quote).Select(x => x.Id).ToArray();
        if (request.SessionId.HasValue)
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await PrepareSession(request, excludedPosts, excludedReviews, excludedQuotes, ct);
            await transaction.CommitAsync(ct);
        }

        // All sources must see the same acknowledgements even if another page commits mid-read.
        await using var snapshot = request.SessionId.HasValue
            ? await db.BeginReadSnapshotAsync(ct)
            : null;
        var follows = await db.Subscriptions.Where(s => s.UserIdWhoSubscribed == request.UserId)
            .Select(s => s.SubscribedUserId).ToArrayAsync(ct);
        var favorites = db.Users.Where(u => u.Id == request.UserId)
            .SelectMany(u => u.FavoriteCategories).SelectMany(c => c.BookCategories).Select(b => b.BookId);
        var relevant = db.ActiveBooks.Where(b => b.UserId == request.UserId)
            .Select(b => b.BookId).Concat(favorites);
        var hasInterests = await relevant.AnyAsync(ct);
        var relevantPosts = db.PostBooks.Where(link => relevant.Contains(link.BookId)).Select(link => link.PostId);

        var posts = db.Posts.AsNoTracking()
            .Where(p => p.UserId != request.UserId &&
                (!request.Before.HasValue || p.TimeOfCreation <= request.Before) && !excludedPosts.Contains(p.Id) &&
                (!request.SessionId.HasValue || !db.FeedDeliveries.Any(d => d.UserId == request.UserId &&
                    d.SessionId == request.SessionId && d.ItemType == FeedItemTypes.Post && d.ItemId == p.Id)) &&
                db.FeedViews.Any(v => v.UserId == request.UserId &&
                    v.ItemType == FeedItemTypes.Post && v.ItemId == p.Id) == request.Seen)
            .Select(p => new FeedCandidate
            {
                Type = FeedItemTypes.Post,
                Id = p.Id,
                UserId = p.UserId,
                UserName = p.User.UserName,
                Content = p.Content,
                CreatedAt = p.TimeOfCreation,
                Following = follows.Contains(p.UserId),
                Relevant = hasInterests && relevantPosts.Contains(p.Id)
            });

        var reviews = FeedPresentation.Reviews(db).AsNoTracking()
            .Where(p => p.UserId != request.UserId &&
                (!request.Before.HasValue || p.TimeOfCreation <= request.Before) && !excludedReviews.Contains(p.Id) &&
                (!request.SessionId.HasValue || !db.FeedDeliveries.Any(d => d.UserId == request.UserId &&
                    d.SessionId == request.SessionId && d.ItemType == FeedItemTypes.Review && d.ItemId == p.Id)) &&
                db.FeedViews.Any(v => v.UserId == request.UserId &&
                    v.ItemType == FeedItemTypes.Review && v.ItemId == p.Id) == request.Seen)
            .Select(p => new FeedCandidate
            {
                Type = FeedItemTypes.Review,
                Id = p.Id,
                UserId = p.UserId,
                UserName = p.User.UserName,
                Content = p.Description,
                CreatedAt = p.TimeOfCreation,
                BookId = p.BookId,
                BookTitle = p.Book.Title,
                Following = follows.Contains(p.UserId),
                Relevant = hasInterests && relevant.Contains(p.BookId),
                Grade = p.Grade
            });

        var quotes = db.BookNotes.AsNoTracking()
            .Where(p => p.IsQuote && p.ActiveBook.UserId != request.UserId &&
                (!request.Before.HasValue || p.TimeOfCreation <= request.Before) && !excludedQuotes.Contains(p.Id) &&
                (!request.SessionId.HasValue || !db.FeedDeliveries.Any(d => d.UserId == request.UserId &&
                    d.SessionId == request.SessionId && d.ItemType == FeedItemTypes.Quote && d.ItemId == p.Id)) &&
                db.FeedViews.Any(v => v.UserId == request.UserId &&
                    v.ItemType == FeedItemTypes.Quote && v.ItemId == p.Id) == request.Seen)
            .Select(p => new FeedCandidate
            {
                Type = FeedItemTypes.Quote,
                Id = p.Id,
                UserId = p.ActiveBook.UserId,
                UserName = p.ActiveBook.User.UserName,
                Content = p.Note,
                CreatedAt = p.TimeOfCreation,
                BookId = p.ActiveBook.BookId,
                BookTitle = p.ActiveBook.Book.Title,
                Following = follows.Contains(p.ActiveBook.UserId),
                Relevant = hasInterests && relevant.Contains(p.ActiveBook.BookId)
            });

        var all = new List<FeedItem>();
        foreach (var source in new[] { posts, reviews, quotes })
        {
            if (follows.Length > 0)
            {
                var followed = await source.Where(p => p.Following).OrderByDescending(p => p.CreatedAt)
                    .ThenBy(p => p.Id).Take(20).ToListAsync(ct);
                all.AddRange(followed.Select(p => p.ToItem()));
            }

            var suggestions = source.Where(p => !p.Following);
            var ordered = hasInterests
                ? suggestions.OrderByDescending(p => p.Relevant).ThenByDescending(p => p.CreatedAt)
                : suggestions.OrderByDescending(p => p.CreatedAt);
            var recommended = await ordered.ThenBy(p => p.Id).Take(20).ToListAsync(ct);
            all.AddRange(recommended.Select(p => p.ToItem()));
        }

        var result = SelectItems(all, hasInterests);

        if (snapshot != null)
        {
            await snapshot.CommitAsync(ct);
        }

        return await FeedPresentation.PopulateAsync(db, result, request.UserId, request.AvatarUrls, ct);
    }

    private async Task PrepareSession(GetFeed request, Guid[] posts, Guid[] reviews, Guid[] quotes, CancellationToken ct)
    {
        await db.AcquireLockAsync($"feed-sessions:{request.UserId}", ct);
        var now = DateTime.UtcNow;
        var session = await db.FeedSessions.SingleOrDefaultAsync(
            s => s.UserId == request.UserId && s.Id == request.SessionId, ct);
        if (session == null)
        {
            var oldSessions = await db.FeedSessions.Where(s => s.UserId == request.UserId)
                .OrderByDescending(s => s.LastActivity).Skip(9).ToListAsync(ct);
            db.FeedSessions.RemoveRange(oldSessions);
            db.FeedSessions.Add(new FeedSession
            {
                UserId = request.UserId,
                Id = request.SessionId.Value,
                LastActivity = now
            });
        }
        else
            session.LastActivity = now;

        await db.SaveChangesAsync(ct);
        await db.FeedSessions.Where(s => s.UserId == request.UserId &&
                s.LastActivity < now.AddDays(-1) && s.Id != request.SessionId)
            .ExecuteDeleteAsync(ct);

        if (posts.Length == 0 && reviews.Length == 0 && quotes.Length == 0)
        {
            return;
        }

        await Record(FeedItemTypes.Post, posts, db.Posts.Where(p => p.UserId != request.UserId).Select(p => p.Id));
        await Record(FeedItemTypes.Review, reviews,
            FeedPresentation.Reviews(db).Where(p => p.UserId != request.UserId).Select(p => p.Id));
        await Record(FeedItemTypes.Quote, quotes,
            db.BookNotes.Where(p => p.IsQuote && p.ActiveBook.UserId != request.UserId).Select(p => p.Id));
        await db.SaveChangesAsync(ct);

        async Task Record(string type, Guid[] ids, IQueryable<Guid> valid)
        {
            if (ids.Length == 0)
            {
                return;
            }

            var pending = await valid.Where(id => ids.Contains(id) && !db.FeedDeliveries.Any(d =>
                d.UserId == request.UserId && d.SessionId == request.SessionId &&
                d.ItemType == type && d.ItemId == id)).ToArrayAsync(ct);
            db.FeedDeliveries.AddRange(pending.Select(id => new FeedDelivery
            {
                UserId = request.UserId,
                SessionId = request.SessionId.Value,
                ItemType = type,
                ItemId = id
            }));
        }
    }

    private static List<FeedItem> SelectItems(List<FeedItem> all, bool hasInterests)
    {
        var following = all.Where(p => p.Following).OrderByDescending(p => p.CreatedAt).ThenBy(p => p.Id).ToList();
        var suggestions = all.Where(p => !p.Following);
        var ordered = hasInterests
            ? suggestions.OrderByDescending(p => p.Relevant).ThenByDescending(p => p.CreatedAt)
            : suggestions.OrderByDescending(p => p.CreatedAt);
        var recommendations = ordered.ThenBy(p => p.Id).ToList();
        var result = new List<FeedItem>();
        while (result.Count < 20 && (following.Count > 0 || recommendations.Count > 0))
        {
            var useRecommendation = recommendations.Count > 0 && (following.Count == 0 || result.Count % 4 == 3);
            var source = useRecommendation ? recommendations : following;
            var index = result.Count == 0 ? 0 : source.FindIndex(item => item.UserId != result[^1].UserId &&
                (useRecommendation ? item.Relevant == source[0].Relevant : true));
            if (index < 0)
                index = 0;
            result.Add(source[index]);
            source.RemoveAt(index);
        }

        return result;
    }
}
