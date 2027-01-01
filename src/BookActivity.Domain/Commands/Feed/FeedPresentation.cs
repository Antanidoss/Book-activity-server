using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Commands.AppUserCommands;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.Feed;

internal static class FeedPresentation
{
    internal static IQueryable<BookOpinion> Reviews(IDbContext db) =>
        db.BookOpinions.Where(o => !string.IsNullOrWhiteSpace(o.Description));

    public static async Task<IReadOnlyList<FeedItem>> PopulateAsync(
        IDbContext db, IReadOnlyList<FeedItem> items, Guid? viewerId, bool avatarUrls, CancellationToken ct)
    {
        if (items.Count == 0)
        {
            return items;
        }

        var users = items.Select(i => i.UserId).Distinct().ToArray();
        var posts = items.Where(i => i.Type == FeedItemTypes.Post).Select(i => i.Id).ToArray();
        var quotes = items.Where(i => i.Type == FeedItemTypes.Quote).Select(i => i.Id).ToArray();
        var reviews = items.Where(i => i.Type == FeedItemTypes.Review).Select(i => i.Id).ToArray();
        var likes = await db.PostLikes.Where(l => posts.Contains(l.PostId))
            .Select(l => new { Type = FeedItemTypes.Post, Id = l.PostId, l.UserId })
            .Concat(db.BookNoteLikes.Where(l => quotes.Contains(l.BookNoteId) && l.BookNote.IsQuote)
                .Select(l => new { Type = FeedItemTypes.Quote, Id = l.BookNoteId, UserId = l.UserIdWhoLike }))
            .Concat(db.BookOpinionLikes.Where(l => reviews.Contains(l.BookOpinion.Id))
                .Select(l => new { Type = FeedItemTypes.Review, Id = l.BookOpinion.Id, UserId = l.UserIdWhoLike }))
            .GroupBy(l => new { l.Type, l.Id })
            .Select(g => new
            {
                g.Key.Type,
                g.Key.Id,
                Count = g.Count(),
                Liked = g.Count(l => l.UserId == viewerId) > 0
            })
            .ToDictionaryAsync(l => (l.Type, l.Id), ct);

        var summaries = await db.Posts.AsNoTracking().Where(p => posts.Contains(p.Id))
            .Select(p => new { p.Id, p.Title, p.Preview, p.TimeOfUpdate, HasCover = p.CoverContentType != null, ImageCount = p.Images.Count })
            .ToDictionaryAsync(p => p.Id, ct);
        var itemIds = items.Select(i => i.Id).Distinct().ToArray();
        var viewCounts = await db.FeedViews.Where(v => itemIds.Contains(v.ItemId))
            .GroupBy(v => new { v.ItemType, v.ItemId })
            .Select(g => new { g.Key.ItemType, g.Key.ItemId, Count = g.Count() })
            .ToDictionaryAsync(v => (v.ItemType, v.ItemId), v => v.Count, ct);
        var commentCounts = await db.PostComments.AsNoTracking().Where(c => posts.Contains(c.PostId))
            .GroupBy(c => c.PostId).Select(g => new { PostId = g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.PostId, g => g.Count, ct);
        var authors = db.Users.Where(u => users.Contains(u.Id) && u.AvatarImage != null);
        var avatars = avatarUrls
            ? await AvatarUrlsAsync(authors, ct)
            : await authors.Select(u => new { u.Id, u.AvatarImage })
                .ToDictionaryAsync(u => u.Id, u => Convert.ToBase64String(u.AvatarImage), ct);
        var links = await db.PostBooks.AsNoTracking().Where(p => posts.Contains(p.PostId))
            .Select(p => new { p.PostId, p.BookId }).ToListAsync(ct);
        var bookIds = links.Select(p => p.BookId).Concat(items.Where(i => i.BookId.HasValue).Select(i => i.BookId.Value)).Distinct().ToArray();
        var byId = await db.Books.Where(b => bookIds.Contains(b.Id))
            .Select(b => new FeedBook(b.Id, b.Title,
                BookCover.Url(b.Id, b.TimeOfCreation, b.TimeOfUpdate, b.GoogleCoverIsbn), b.OpenLibraryCoverId))
            .ToDictionaryAsync(b => b.Id, ct);
        var booksByPost = links.Where(link => byId.ContainsKey(link.BookId)).ToLookup(link => link.PostId, link => byId[link.BookId]);

        foreach (var item in items)
        {
            var avatar = avatars.GetValueOrDefault(item.UserId);
            item.AvatarUrl = avatarUrls ? avatar : null;
            item.AvatarDataBase64 = avatarUrls ? null : avatar;
            item.ViewCount = viewCounts.GetValueOrDefault((item.Type, item.Id));
            var like = likes.GetValueOrDefault((item.Type, item.Id));
            item.LikesCount = like?.Count ?? 0;
            item.HasLike = like?.Liked ?? false;

            if (item.Type == FeedItemTypes.Post && summaries.TryGetValue(item.Id, out var summary))
            {
                item.CommentCount = commentCounts.GetValueOrDefault(item.Id);
                item.Version = EditPost.VersionOf(summary.TimeOfUpdate);
                item.Title = summary.Title;
                item.Preview = summary.Preview;
                item.HasCover = summary.HasCover;
                item.ImageCount = summary.ImageCount;
                item.Books = booksByPost[item.Id].ToArray();
            }
            else if (item.BookId is Guid bookId && byId.TryGetValue(bookId, out var book))
            {
                item.Books = [book];
            }
        }

        return items;
    }

    internal static Task<Dictionary<Guid, string>> AvatarUrlsAsync(IQueryable<AppUser> authors, CancellationToken ct) =>
        authors.Where(u => u.AvatarImage.Length >= 1 && u.AvatarImage.Length <= AppUserCommand.MaxAvatarBytes)
            .Select(u => new { u.Id, Version = SHA256.HashData(u.AvatarImage) })
            .ToDictionaryAsync(u => u.Id, u => $"/api/feed/avatars/{u.Id}?v={Convert.ToHexString(u.Version)}", ct);
}
