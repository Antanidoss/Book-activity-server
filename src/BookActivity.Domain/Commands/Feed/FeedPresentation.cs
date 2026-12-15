using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.Feed;

internal static class FeedPresentation
{
    public static async Task<IReadOnlyList<FeedItem>> PopulateAsync(IDbContext db, IReadOnlyList<FeedItem> items, CancellationToken ct)
    {
        var users = items.Select(i => i.UserId).Distinct().ToArray();
        var posts = items.Where(i => i.Type == FeedItemTypes.Post).Select(i => i.Id).ToArray();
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
        var avatars = await db.Users.AsNoTracking().Where(u => users.Contains(u.Id))
            .Select(u => new { u.Id, u.AvatarImage }).ToListAsync(ct);
        var links = await db.PostBooks.AsNoTracking().Where(p => posts.Contains(p.PostId))
            .Select(p => new { p.PostId, p.BookId }).ToListAsync(ct);
        var bookIds = links.Select(p => p.BookId).Concat(items.Where(i => i.BookId.HasValue).Select(i => i.BookId.Value)).Distinct().ToArray();
        var books = await db.Books.AsNoTracking().Where(b => bookIds.Contains(b.Id))
            .Select(b => new { b.Id, b.Title, b.ImageData, b.OpenLibraryCoverId }).ToListAsync(ct);
        var byId = books.ToDictionary(b => b.Id, b => new FeedBook(b.Id, b.Title, b.ImageData == null ? null : Convert.ToBase64String(b.ImageData), b.OpenLibraryCoverId));
        var booksByPost = links.Where(link => byId.ContainsKey(link.BookId)).ToLookup(link => link.PostId, link => byId[link.BookId]);
        var byUser = avatars.ToDictionary(a => a.Id, a => a.AvatarImage == null ? null : Convert.ToBase64String(a.AvatarImage));
        foreach (var item in items)
        {
            item.AvatarDataBase64 = byUser.GetValueOrDefault(item.UserId);
            item.ViewCount = viewCounts.GetValueOrDefault((item.Type, item.Id));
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
}
