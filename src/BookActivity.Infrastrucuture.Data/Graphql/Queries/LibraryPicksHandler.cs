using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using MediatR;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

internal sealed class LibraryPicksHandler(BookActivityContext db)
    : IRequestHandler<GetLibraryPicks, LibrarySection[]>
{
    private const int SectionSize = 8;
    private const float HighRating = 4;

    public async Task<LibrarySection[]> Handle(GetLibraryPicks request, CancellationToken ct)
    {
        var sections = new List<(LibrarySectionKind Kind, Guid[] Ids)>();
        var used = new List<Guid>();

        async Task Add(LibrarySectionKind kind, IQueryable<Guid> query, int take = SectionSize)
        {
            var ids = await query.Take(take).ToArrayAsync(ct);
            if (ids.Length > 0)
            {
                sections.Add((kind, ids));
                used.AddRange(ids);
            }
        }

        if (request.UserId is Guid userId)
        {
            await Add(LibrarySectionKind.Personal, Personal(userId));
        }

        await Add(LibrarySectionKind.Popular, db.ActiveBooks.Where(a => !used.Contains(a.BookId))
            .GroupBy(a => a.BookId).OrderByDescending(g => g.Select(a => a.UserId).Distinct().Count())
            .ThenBy(g => g.Key).Select(g => g.Key));
        await Add(LibrarySectionKind.Rated, db.BookOpinions.Where(o => !used.Contains(o.BookId))
            .GroupBy(o => o.BookId).Where(g => g.Average(o => o.Grade) >= HighRating)
            .OrderByDescending(g => g.Average(o => o.Grade)).ThenByDescending(g => g.Count())
            .ThenBy(g => g.Key).Select(g => g.Key));

        var remaining = db.Books.Where(b => !used.Contains(b.Id));
        var count = await remaining.CountAsync(ct);
        var recent = count < 6 ? count : Math.Min(SectionSize, count / 2);
        await Add(LibrarySectionKind.Recent, remaining.OrderByDescending(b => b.TimeOfCreation)
            .ThenBy(b => b.Id).Select(b => b.Id), recent);
        if (count > recent)
        {
            // Book IDs are random UUIDs. Move the window daily without shuffling the entire catalog.
            var day = DateOnly.FromDateTime(DateTime.UtcNow).DayNumber;
            var skip = new Random(day).Next(Math.Max(1, count - recent - SectionSize + 1));
            await Add(LibrarySectionKind.Daily, remaining.OrderBy(b => b.Id).Skip(skip).Select(b => b.Id));
        }

        var books = await CatalogQueryHandlers.WithAuthorsForPicks(
                db.Books.AsNoTracking().Where(b => used.Contains(b.Id)))
            .ToDictionaryAsync(b => b.Id, ct);
        return sections.Select(s => new LibrarySection(s.Kind,
                s.Ids.Where(books.ContainsKey).Select(id => books[id]).ToArray()))
            .Where(s => s.Items.Length > 0).ToArray();
    }

    private IQueryable<Guid> Personal(Guid userId)
    {
        var liked = db.BookOpinions.Where(o => o.UserId == userId && o.Grade >= HighRating).Select(o => o.Book);
        var finished = db.ActiveBooks.Where(a => a.UserId == userId
                && (a.ReadingFraction >= 1 || a.ReadingNumber > 1)
                && !a.Book.BookOpinions.Any(o => o.UserId == userId && o.Grade < HighRating))
            .Select(a => a.Book);
        var authors = liked.SelectMany(b => b.BookAuthors).Select(a => a.AuthorId)
            .Union(finished.SelectMany(b => b.BookAuthors).Select(a => a.AuthorId));
        var categories = db.Users.Where(u => u.Id == userId).SelectMany(u => u.FavoriteCategories)
            .Select(c => c.Id).Union(liked.SelectMany(b => b.BookCategories).Select(c => c.CategoryId));

        var matches = db.Set<BookAuthor>().Where(a => authors.Contains(a.AuthorId)).Select(a => a.BookId)
            .Concat(db.Set<BookCategory>().Where(c => categories.Contains(c.CategoryId)).Select(c => c.BookId))
            .GroupBy(id => id).Select(g => new { Id = g.Key, Count = g.Count() });

        return from match in matches
               join book in db.Books on match.Id equals book.Id
               where !book.ActiveBooks.Any(a => a.UserId == userId)
                   && !book.BookOpinions.Any(o => o.UserId == userId)
               orderby match.Count descending, book.TimeOfCreation descending, book.Id
               select book.Id;
    }
}
