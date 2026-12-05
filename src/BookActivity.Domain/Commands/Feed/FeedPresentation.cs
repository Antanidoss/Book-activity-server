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
        var posts = items.Where(i => i.Type == "post").Select(i => i.Id).ToArray();
        var avatars = await db.Users.AsNoTracking().Where(u => users.Contains(u.Id))
            .Select(u => new { u.Id, u.AvatarImage }).ToListAsync(ct);
        var links = await db.PostBooks.AsNoTracking().Where(p => posts.Contains(p.PostId))
            .Select(p => new { p.PostId, p.BookId }).ToListAsync(ct);
        var bookIds = links.Select(p => p.BookId).Concat(items.Where(i => i.Type == "post" && i.BookId.HasValue).Select(i => i.BookId.Value)).Distinct().ToArray();
        var books = await db.Books.AsNoTracking().Where(b => bookIds.Contains(b.Id))
            .Select(b => new { b.Id, b.Title, b.ImageData }).ToListAsync(ct);
        var byId = books.ToDictionary(b => b.Id, b => new FeedBook(b.Id, b.Title, b.ImageData == null ? null : Convert.ToBase64String(b.ImageData)));
        var byUser = avatars.ToDictionary(a => a.Id, a => a.AvatarImage == null ? null : Convert.ToBase64String(a.AvatarImage));
        foreach (var item in items)
        {
            item.AvatarDataBase64 = byUser.GetValueOrDefault(item.UserId);
            if (item.Type != "post")
                continue;
            var ids = (item.BookId.HasValue ? new[] { item.BookId.Value } : Array.Empty<Guid>())
                .Concat(links.Where(p => p.PostId == item.Id).Select(p => p.BookId)).Distinct();
            item.Books = ids.Where(byId.ContainsKey).Select(id => byId[id]).ToArray();
        }

        return items;
    }
}
