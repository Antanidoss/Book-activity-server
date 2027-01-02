using BookActivity.Domain.Dna;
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

internal sealed class ReaderPicksHandler(BookActivityContext db) : IRequestHandler<GetReaderPicks, ReaderSection[]>
{
    private const int Page = 12;
    private const int Pool = 3 * Page;

    public async Task<ReaderSection[]> Handle(GetReaderPicks request, CancellationToken ct)
    {
        var viewer = request.UserId;
        var following = db.Subscriptions.Where(s => s.UserIdWhoSubscribed == viewer).Select(s => s.SubscribedUserId);
        var eligible = CatalogQueryHandlers.Readers(db, viewer);
        var eligibleIds = eligible.Select(u => u.Id);
        var mine = db.ActiveBooks.Where(b => b.UserId == viewer);
        var current = mine.Where(b => b.ReadingFraction < 1)
            .GroupBy(b => b.BookId).Select(g => new { BookId = g.Key, Progress = g.Max(b => b.ReadingFraction) });
        var pairs = from b in db.ActiveBooks
                    join reading in current on b.BookId equals reading.BookId
                    where b.ReadingFraction < 1 && eligibleIds.Contains(b.UserId)
                    group b by new
                    {
                        b.UserId,
                        b.BookId,
                        reading.Progress
                    } into g
                    select new
                    {
                        g.Key.UserId,
                        g.Key.BookId,
                        Mine = g.Key.Progress,
                        Progress = g.Max(b => b.ReadingFraction)
                    };
        var closest = pairs.GroupBy(p => p.UserId).OrderBy(g => g.Min(p => Math.Abs(p.Progress - p.Mine)))
            .ThenBy(g => g.Key).Select(g => g.Key).Take(Pool);
        var matches = await pairs.Where(p => closest.Contains(p.UserId))
            .OrderBy(p => Math.Abs(p.Progress - p.Mine)).ThenBy(p => p.BookId).ThenBy(p => p.UserId)
            .ToArrayAsync(ct);
        // Reserve one slot per reader before filling the remaining slots with other shared books.
        var together = matches.DistinctBy(p => p.UserId).Union(matches).Take(Pool)
            .OrderBy(p => Math.Abs(p.Progress - p.Mine)).ToArray();

        var circle = await db.Subscriptions.Where(s => following.Contains(s.UserIdWhoSubscribed)
                && eligibleIds.Contains(s.SubscribedUserId))
            .GroupBy(s => s.SubscribedUserId)
            .Select(g => new { Id = g.Key, Count = g.Select(s => s.UserIdWhoSubscribed).Distinct().Count() })
            .OrderByDescending(s => s.Count).ThenBy(s => s.Id).Take(Page).ToArrayAsync(ct);

        var completed = db.ActiveBooks.Where(b => b.ReadingFraction >= 1 || b.ReadingNumber > 1);
        var myBooks = await completed.Where(b => b.UserId == viewer).Select(b => b.BookId)
            .Union(db.BookOpinions.Where(o => o.UserId == viewer).Select(o => o.BookId)).ToArrayAsync(ct);
        var likes = db.BookOpinions.Where(o => o.UserId == viewer && o.Grade >= ReaderMatch.High).Select(o => o.Book);
        var myCategories = await db.Users.Where(u => u.Id == viewer).SelectMany(u => u.FavoriteCategories)
            .Select(c => c.Id).Union(likes.SelectMany(b => b.BookCategories).Select(c => c.CategoryId))
            .ToArrayAsync(ct);
        var traits = myBooks.Length == 0
            ? []
            : await db.CurrentAnalyses().Where(a => likes.Any(b => b.Id == a.BookId))
                .Select(a => a.Scores).ToArrayAsync(ct);
        var candidates = myBooks.Length == 0 && myCategories.Length == 0
            ? []
            : await Candidates(eligibleIds, completed, likes, myBooks, myCategories, traits, ct);
        var ids = candidates.Concat(circle.Select(c => c.Id))
            .Concat(together.Select(t => t.UserId))
            .Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }

        var people = await eligible.Where(u => ids.Contains(u.Id)).Select(u => new
        {
            u.Id,
            Category = u.FavoriteCategories.Where(c => myCategories.Contains(c.Id))
                .OrderBy(c => c.Id).Select(c => c.Title).FirstOrDefault()
        }).ToArrayAsync(ct);
        var finished = await completed.Where(b => ids.Contains(b.UserId) && myBooks.Contains(b.BookId))
            .Select(b => new { b.UserId, b.BookId }).Distinct().ToListAsync(ct);
        var read = finished.ToLookup(b => b.UserId, b => b.BookId);
        var ratings = await db.BookOpinions.Where(o => o.UserId == viewer ||
                (ids.Contains(o.UserId) && (myBooks.Contains(o.BookId) || o.Grade >= ReaderMatch.High)))
            .Select(o => new { o.UserId, o.BookId, o.Grade }).ToArrayAsync(ct);
        var grades = ratings.ToLookup(o => o.UserId);
        var myGrades = grades[viewer].ToDictionary(o => o.BookId, o => o.Grade);
        var likedIds = ratings.Where(o => o.Grade >= ReaderMatch.High).Select(o => o.BookId).Distinct().ToArray();
        var scores = await db.CurrentAnalyses().Where(a => likedIds.Contains(a.BookId))
            .Select(a => new { a.BookId, a.Scores })
            .ToDictionaryAsync(a => a.BookId, a => a.Scores, ct);
        var owned = await mine.Select(b => b.BookId)
            .Union(db.LibraryPlans.Where(p => p.UserId == viewer).Select(p => p.BookId))
            .Union(db.BookShelves.Where(s => s.UserId == viewer).SelectMany(s => s.Items).Select(i => i.BookId))
            .Union(db.Users.Where(u => u.Id == viewer).SelectMany(u => u.WantedBooks).Select(b => b.Id))
            .ToListAsync(ct);
        var known = owned.Concat(myBooks).ToHashSet();
        var shared = myBooks.ToHashSet();
        var ranked = people.ToDictionary(p => p.Id, p => ReaderMatch.Compare(myGrades,
            grades[p.Id].ToDictionary(o => o.BookId, o => o.Grade), read[p.Id], shared, known, p.Category,
            traits, scores));

        var pool = candidates.Where(ranked.ContainsKey).OrderByDescending(id => ranked[id].Rank).ToArray();
        var daily = Daily(pool, viewer);
        var discover = daily.Where(id => ranked[id].Discoveries.Length > 0).Take(Page).ToArray();
        var selected = daily.Take(Pool).Concat(discover).Concat(circle.Select(c => c.Id))
            .Concat(together.Select(t => t.UserId)).Where(ranked.ContainsKey).Distinct().ToArray();
        var users = await eligible.AsNoTracking().Where(u => selected.Contains(u.Id))
            .Select(u => new AppUser(u.UserName, u.AvatarImage, null)
            {
                Id = u.Id,
                FirstName = u.FirstName,
                LastName = u.LastName,
                Description = u.Description,
                FavoriteCategories = request.IncludeCategories ? u.FavoriteCategories.ToList() : null
            }).ToDictionaryAsync(u => u.Id, ct);
        var bookIds = selected.SelectMany(id => ranked[id].Common.Take(3))
            .Concat(discover.SelectMany(id => ranked[id].Discoveries))
            .Concat(together.Select(t => t.BookId)).Distinct().ToArray();
        var titles = db.Books.AsNoTracking().Where(b => bookIds.Contains(b.Id));
        var books = await (request.IncludeBookDetails
            ? CatalogQueryHandlers.WithAuthorsForPicks(titles)
            : titles.Select(b => new Book(b.Id)
            {
                Title = b.Title,
                PublicEditionId = b.PublicEditionId,
                Isbn = b.Isbn,
                IsDescriptionMachineTranslated = b.IsDescriptionMachineTranslated,
                LastEditedByAdminId = b.LastEditedByAdminId,
                TimeOfCreation = b.TimeOfCreation,
                TimeOfUpdate = b.TimeOfUpdate,
                GoogleCoverIsbn = b.GoogleCoverIsbn,
                OpenLibraryCoverId = b.OpenLibraryCoverId
            })).ToDictionaryAsync(b => b.Id, ct);

        ReaderPick Pick(Guid id, IEnumerable<Guid> titles)
        {
            var p = ranked[id];
            var examples = titles.Where(books.ContainsKey).Take(3).Select(b => new ReaderPickBook(books[b],
                p.Other.TryGetValue(b, out var grade) ? grade : null,
                myGrades.TryGetValue(b, out var mine) ? mine : null)).ToArray();
            return new ReaderPick(users[id], examples, p.Match, p.Common.Length, p.Close, SharedCategory: p.Category);
        }

        var sections = new List<ReaderSection>();
        void Add(ReaderSectionKind kind, IEnumerable<ReaderPick> picks)
        {
            var items = picks.ToArray();
            if (items.Length > 0)
            {
                sections.Add(new ReaderSection(kind, items));
            }
        }

        Add(ReaderSectionKind.Similar, daily.Take(Pool).Where(users.ContainsKey)
            .Select(id => Pick(id, ranked[id].Common)));
        Add(ReaderSectionKind.Together, together.Where(t => users.ContainsKey(t.UserId) && books.ContainsKey(t.BookId))
            .Select(t => Pick(t.UserId, [t.BookId]) with
            {
                Progress = (int)Math.Round(t.Progress * 100),
                MyProgress = (int)Math.Round(t.Mine * 100)
            }));
        Add(ReaderSectionKind.Discover, discover.Where(users.ContainsKey)
            .Select(id => Pick(id, ranked[id].Discoveries)));
        Add(ReaderSectionKind.Circle, circle.Where(c => users.ContainsKey(c.Id))
            .Select(c => Pick(c.Id, ranked[c.Id].Common) with { MutualCount = c.Count }));
        return sections.ToArray();
    }

    private async Task<Guid[]> Candidates(IQueryable<Guid> eligibleIds, IQueryable<ActiveBook> completed,
        IQueryable<Book> liked, Guid[] myBooks, Guid[] myCategories, int[][] traits, CancellationToken ct)
    {
        var authors = liked.SelectMany(b => b.BookAuthors).Select(a => a.AuthorId);
        var likes = db.BookOpinions.Where(o => o.Grade >= ReaderMatch.High);
        var strong = Enumerable.Range(0, DnaTrait.Keys.Length)
            .Where(i => traits.Any(t => t[i] >= ReaderMatch.High)).ToArray();
        var similarBooks = db.CurrentAnalyses().Where(a => strong.Any(i => a.Scores[i] >= ReaderMatch.High));
        var related = likes.Where(o => o.Book.BookCategories.Any(c => myCategories.Contains(c.CategoryId))
            || o.Book.BookAuthors.Any(a => authors.Contains(a.AuthorId))
            || similarBooks.Any(a => a.BookId == o.BookId));

        // Shortlist with public signals before fetching any avatars, covers or individual ratings.
        var signals = completed.Where(b => myBooks.Contains(b.BookId)).Select(b => b.UserId)
            .Concat(db.BookOpinions.Where(o => myBooks.Contains(o.BookId)).Select(o => o.UserId))
            .Concat(related.Select(o => o.UserId))
            .Concat(db.Users.Where(u => u.FavoriteCategories.Any(c => myCategories.Contains(c.Id))).Select(u => u.Id));
        return await signals.Where(id => eligibleIds.Contains(id)).GroupBy(id => id)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => g.Key)
            .Take(3 * Pool).ToArrayAsync(ct);
    }

    private static Guid[] Daily(Guid[] pool, Guid viewer)
    {
        var day = DateOnly.FromDateTime(DateTime.UtcNow).DayNumber;
        var random = new Random(day ^ viewer.GetHashCode());
        var best = pool.Skip(6).Take(2 * Page - 6).ToArray();
        var others = pool.Skip(2 * Page).ToArray();
        random.Shuffle(best);
        random.Shuffle(others);

        // Six closest matches, four other strong candidates and two from the wider pool.
        return pool.Take(6).Concat(best.Take(4)).Concat(others.Take(2))
            .Concat(best).Concat(others).Distinct().ToArray();
    }
}
