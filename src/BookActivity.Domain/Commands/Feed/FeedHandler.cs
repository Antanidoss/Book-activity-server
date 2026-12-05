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

internal sealed class FeedHandler(IDbContext db) : IRequestHandler<GetFeed, IReadOnlyList<FeedItem>>, IRequestHandler<GetPost, FeedItem>,
    IRequestHandler<GetPosts, IReadOnlyList<FeedItem>>, IRequestHandler<CreatePost, bool>,
    IRequestHandler<DeletePost, bool>, IRequestHandler<MarkFeedViews, bool>
{
    private sealed class Candidate
    {
        public string Type
        {
            get; set;
        }
        public Guid Id
        {
            get; set;
        }
        public Guid UserId
        {
            get; set;
        }
        public string UserName
        {
            get; set;
        }
        public string Content
        {
            get; set;
        }
        public DateTime CreatedAt
        {
            get; set;
        }
        public Guid? BookId
        {
            get; set;
        }
        public string BookTitle
        {
            get; set;
        }
        public bool Following
        {
            get; set;
        }
        public bool Relevant
        {
            get; set;
        }
        public float? Grade
        {
            get; set;
        }
        public FeedItem ToItem() => new(Type, Id, UserId, UserName, Content, CreatedAt, BookId, BookTitle, Following, Relevant, Grade);
    }
    public async Task<IReadOnlyList<FeedItem>> Handle(GetPosts request, CancellationToken ct)
    {
        var items = await db.Posts.AsNoTracking().Where(p => p.UserId == request.UserId && (!request.Before.HasValue || p.TimeOfCreation < request.Before || (p.TimeOfCreation == request.Before && p.Id.CompareTo(request.AfterId.Value) > 0))).OrderByDescending(p => p.TimeOfCreation).ThenBy(p => p.Id).Take(20)
            .Select(p => new FeedItem("post", p.Id, p.UserId, p.User.UserName, p.Content, p.TimeOfCreation, p.BookId, p.Book.Title, false, false, null)).ToListAsync(ct);
        return await FeedPresentation.PopulateAsync(db, items, ct);
    }

    public async Task<FeedItem> Handle(GetPost request, CancellationToken ct)
    {
        var item = await db.Posts.AsNoTracking().Where(p => p.Id == request.Id)
            .Select(p => new FeedItem("post", p.Id, p.UserId, p.User.UserName, p.Content, p.TimeOfCreation, p.BookId, p.Book.Title, false, false, null)).SingleOrDefaultAsync(ct);
        if (item == null) return null;
        await FeedPresentation.PopulateAsync(db, new[] { item }, ct);
        return item;
    }

    public async Task<bool> Handle(CreatePost request, CancellationToken ct)
    {
        if (!new CreatePostValidation().Validate(request).IsValid)
            return false;
        if (request.BookIds?.Length > 20) return false;
        var ids = (request.BookIds ?? Array.Empty<Guid>()).Concat(request.BookId.HasValue ? new[] { request.BookId.Value } : Array.Empty<Guid>()).Distinct().ToArray();
        if (ids.Length > 20 || ids.Contains(Guid.Empty) || await db.Books.CountAsync(b => ids.Contains(b.Id), ct) != ids.Length)
            return false;
        var post = new Post { UserId = request.UserId, Content = request.Content, BookId = ids.Length > 0 ? ids[0] : null };
        foreach (var id in ids.Skip(1)) post.Books.Add(new PostBook { PostId = post.Id, BookId = id });
        db.Posts.Add(post);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> Handle(DeletePost request, CancellationToken ct)
    {
        var post = await db.Posts.SingleOrDefaultAsync(p => p.Id == request.Id && p.UserId == request.UserId, ct);
        if (post == null)
            return false;
        db.Posts.Remove(post);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> Handle(MarkFeedViews request, CancellationToken ct)
    {
        if (!new MarkFeedViewsValidation().Validate(request).IsValid)
            return false;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.AcquireLockAsync($"feed-views:{request.UserId}", ct);
        var ids = request.Items.Select(item => item.Id).Distinct().ToArray();
        var posts = await db.Posts.Where(p => ids.Contains(p.Id) && p.UserId != request.UserId).Select(p => p.Id).ToArrayAsync(ct);
        var reviews = await db.BookOpinions.Where(p => ids.Contains(p.Id) && p.UserId != request.UserId).Select(p => p.Id).ToArrayAsync(ct);
        var quotes = await db.BookNotes.Where(p => p.IsQuote && ids.Contains(p.Id) && p.ActiveBook.UserId != request.UserId).Select(p => p.Id).ToArrayAsync(ct);
        var valid = posts.Select(id => ("post", id)).Concat(reviews.Select(id => ("review", id))).Concat(quotes.Select(id => ("quote", id))).ToHashSet();
        var existing = await db.FeedViews.Where(v => v.UserId == request.UserId && ids.Contains(v.ItemId)).ToListAsync(ct);
        var keys = existing.Select(v => (v.ItemType, v.ItemId)).ToHashSet();
        foreach (var item in request.Items)
            if (valid.Contains((item.Type, item.Id)) && keys.Add((item.Type, item.Id)))
                db.FeedViews.Add(new FeedView { UserId = request.UserId, ItemType = item.Type, ItemId = item.Id });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<FeedItem>> Handle(GetFeed request, CancellationToken ct)
    {
        await using var transaction = request.SessionId.HasValue ? await db.Database.BeginTransactionAsync(ct) : null;
        if (request.SessionId.HasValue)
        {
            await db.AcquireLockAsync($"feed-sessions:{request.UserId}", ct);
            var now = DateTime.UtcNow;
            var session = await db.FeedSessions.SingleOrDefaultAsync(s => s.UserId == request.UserId && s.Id == request.SessionId, ct);
            if (session == null)
            {
                var oldSessions = await db.FeedSessions.Where(s => s.UserId == request.UserId).OrderByDescending(s => s.LastActivity).Skip(9).ToListAsync(ct);
                db.FeedSessions.RemoveRange(oldSessions);
                db.FeedSessions.Add(new FeedSession { UserId = request.UserId, Id = request.SessionId.Value, LastActivity = now });
            }
            else
                session.LastActivity = now;
            await db.SaveChangesAsync(ct);
            await db.FeedSessions.Where(s => s.UserId == request.UserId && s.LastActivity < now.AddDays(-1) && s.Id != request.SessionId).ExecuteDeleteAsync(ct);
            var acknowledged = (request.Exclude ?? Array.Empty<ViewInput>()).Where(x => x != null && (x.Type == "post" || x.Type == "quote" || x.Type == "review")).DistinctBy(x => (x.Type, x.Id)).ToArray();
            var ids = acknowledged.Select(x => x.Id).ToArray();
            var validPosts = await db.Posts.Where(p => ids.Contains(p.Id) && p.UserId != request.UserId).Select(p => p.Id).ToArrayAsync(ct);
            var validReviews = await db.BookOpinions.Where(p => ids.Contains(p.Id) && p.UserId != request.UserId).Select(p => p.Id).ToArrayAsync(ct);
            var validQuotes = await db.BookNotes.Where(p => p.IsQuote && ids.Contains(p.Id) && p.ActiveBook.UserId != request.UserId).Select(p => p.Id).ToArrayAsync(ct);
            var valid = validPosts.Select(id => ("post", id)).Concat(validReviews.Select(id => ("review", id))).Concat(validQuotes.Select(id => ("quote", id))).ToHashSet();
            var recorded = (await db.FeedDeliveries.Where(d => d.UserId == request.UserId && d.SessionId == request.SessionId && ids.Contains(d.ItemId)).ToListAsync(ct)).Select(d => (d.ItemType, d.ItemId)).ToHashSet();
            db.FeedDeliveries.AddRange(acknowledged.Where(item => valid.Contains((item.Type, item.Id)) && recorded.Add((item.Type, item.Id))).Select(item => new FeedDelivery { UserId = request.UserId, SessionId = request.SessionId.Value, ItemType = item.Type, ItemId = item.Id }));
            await db.SaveChangesAsync(ct);
        }

        var follows = await db.Subscriptions.Where(s => s.UserIdWhoSubscribed == request.UserId).Select(s => s.SubscribedUserId).ToArrayAsync(ct);
        var categories = await db.Users.Where(u => u.Id == request.UserId).SelectMany(u => u.FavoriteCategories).Select(c => c.Id).ToListAsync(ct);
        var books = await db.ActiveBooks.Where(b => b.UserId == request.UserId).Select(b => b.BookId).ToListAsync(ct);
        var relevant = await db.Books.Where(b => books.Contains(b.Id) || b.BookCategories.Any(c => categories.Contains(c.CategoryId))).Select(b => b.Id).ToArrayAsync(ct);
        var excluded = (request.Exclude ?? Array.Empty<ViewInput>()).Where(x => x != null).ToArray();
        var excludedPosts = excluded.Where(x => x.Type == "post").Select(x => x.Id).ToArray();
        var excludedReviews = excluded.Where(x => x.Type == "review").Select(x => x.Id).ToArray();
        var excludedQuotes = excluded.Where(x => x.Type == "quote").Select(x => x.Id).ToArray();
        var posts = db.Posts.AsNoTracking().Where(p => p.UserId != request.UserId && (!request.Before.HasValue || p.TimeOfCreation <= request.Before) && !excludedPosts.Contains(p.Id) &&
            (!request.SessionId.HasValue || !db.FeedDeliveries.Any(d => d.UserId == request.UserId && d.SessionId == request.SessionId && d.ItemType == "post" && d.ItemId == p.Id)) &&
            db.FeedViews.Any(v => v.UserId == request.UserId && v.ItemType == "post" && v.ItemId == p.Id) == request.Seen)
            .Select(p => new Candidate
            {
                Type = "post",
                Id = p.Id,
                UserId = p.UserId,
                UserName = p.User.UserName,
                Content = p.Content,
                CreatedAt = p.TimeOfCreation,
                BookId = p.BookId,
                BookTitle = p.Book.Title,
                Following = follows.Contains(p.UserId),
                Relevant = (p.BookId.HasValue && relevant.Contains(p.BookId.Value)) || p.Books.Any(b => relevant.Contains(b.BookId))
            });
        var reviews = db.BookOpinions.AsNoTracking().Where(p => p.UserId != request.UserId && (!request.Before.HasValue || p.TimeOfCreation <= request.Before) && !excludedReviews.Contains(p.Id) &&
            (!request.SessionId.HasValue || !db.FeedDeliveries.Any(d => d.UserId == request.UserId && d.SessionId == request.SessionId && d.ItemType == "review" && d.ItemId == p.Id)) &&
            db.FeedViews.Any(v => v.UserId == request.UserId && v.ItemType == "review" && v.ItemId == p.Id) == request.Seen)
            .Select(p => new Candidate
            {
                Type = "review",
                Id = p.Id,
                UserId = p.UserId,
                UserName = p.User.UserName,
                Content = p.Description,
                CreatedAt = p.TimeOfCreation,
                BookId = p.BookId,
                BookTitle = p.Book.Title,
                Following = follows.Contains(p.UserId),
                Relevant = relevant.Contains(p.BookId),
                Grade = p.Grade
            });
        var quotes = db.BookNotes.AsNoTracking().Where(p => p.IsQuote && p.ActiveBook.UserId != request.UserId && (!request.Before.HasValue || p.TimeOfCreation <= request.Before) && !excludedQuotes.Contains(p.Id) &&
            (!request.SessionId.HasValue || !db.FeedDeliveries.Any(d => d.UserId == request.UserId && d.SessionId == request.SessionId && d.ItemType == "quote" && d.ItemId == p.Id)) &&
            db.FeedViews.Any(v => v.UserId == request.UserId && v.ItemType == "quote" && v.ItemId == p.Id) == request.Seen)
            .Select(p => new Candidate
            {
                Type = "quote",
                Id = p.Id,
                UserId = p.ActiveBook.UserId,
                UserName = p.ActiveBook.User.UserName,
                Content = p.Note,
                CreatedAt = p.TimeOfCreation,
                BookId = p.ActiveBook.BookId,
                BookTitle = p.ActiveBook.Book.Title,
                Following = follows.Contains(p.ActiveBook.UserId),
                Relevant = relevant.Contains(p.ActiveBook.BookId)
            });
        var all = new List<FeedItem>();
        foreach (var source in new[] { posts, reviews, quotes })
        {
            all.AddRange((await source.Where(p => p.Following).OrderByDescending(p => p.CreatedAt).ThenBy(p => p.Id).Take(20).ToListAsync(ct)).Select(p => p.ToItem()));
            all.AddRange((await source.Where(p => !p.Following).OrderByDescending(p => p.Relevant).ThenByDescending(p => p.CreatedAt).ThenBy(p => p.Id).Take(20).ToListAsync(ct)).Select(p => p.ToItem()));
        }

        var following = all.Where(p => p.Following).OrderByDescending(p => p.CreatedAt).ThenBy(p => p.Id).ToList();
        var recommendations = all.Where(p => !p.Following).OrderByDescending(p => p.Relevant).ThenByDescending(p => p.CreatedAt).ThenBy(p => p.Id).ToList();
        var result = new List<FeedItem>();
        while (result.Count < 20 && (following.Count > 0 || recommendations.Count > 0))
        {
            var useRecommendation = recommendations.Count > 0 && (following.Count == 0 || result.Count % 4 == 3);
            var source = useRecommendation ? recommendations : following;
            var index = result.Count == 0 ? 0 : source.FindIndex(item => item.UserId != result[^1].UserId && (useRecommendation ? item.Relevant == source[0].Relevant : true));
            if (index < 0)
                index = 0;
            result.Add(source[index]);
            source.RemoveAt(index);
        }

        if (request.SessionId.HasValue)
        {
            await transaction.CommitAsync(ct);
        }

        return await FeedPresentation.PopulateAsync(db, result, ct);
    }
}
