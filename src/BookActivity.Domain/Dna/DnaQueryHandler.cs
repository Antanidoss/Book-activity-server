using BookActivity.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Dna;

internal sealed class DnaQueryHandler(IDbContext db) :
    IRequestHandler<GetReaderDna, ReaderDna>, IRequestHandler<GetBookDna, BookDna>
{
    private const int Strong = 4;

    public async Task<ReaderDna> Handle(GetReaderDna request, CancellationToken ct)
    {
        var user = request.UserId;
        var completed = await db.Finished(user).CountAsync(ct);
        var favorites = await Favorites(user, ct);
        var counts = Counts(favorites);
        var traits = Enumerable.Range(0, counts.Length).Where(i => counts[i] > 0)
            .Select(i => new
            {
                Index = i,
                Count = counts[i],
                Total = favorites.Count(f => f.Score(i) > 0),
                Examples = favorites.Where(f => f.Score(i) >= Strong).Take(2).Select(f => f.Id).ToArray()
            })
            .OrderByDescending(t => t.Count).ThenBy(t => t.Total).ToArray();
        if (traits.Length == 0)
        {
            return new ReaderDna(completed, favorites.Length, [], null);
        }

        var best = await Recommend(user, traits[0].Index, counts, ct);
        var ids = traits.SelectMany(t => t.Examples).ToHashSet();
        if (best != null)
        {
            ids.Add(best.Value.Id);
        }

        var books = await db.Books.Where(b => ids.Contains(b.Id)).Select(b => new
        {
            b.Id,
            b.Title,
            Authors = b.BookAuthors.OrderBy(a => a.AuthorId)
                .Select(a => (a.Author.FirstName + " " + a.Author.Surname).Trim()).ToArray(),
            b.ImageData,
            b.OpenLibraryCoverId
        }).ToListAsync(ct);
        var cards = books.ToDictionary(b => b.Id, b => new DnaBook(b.Id, b.Title, string.Join(", ", b.Authors),
            b.ImageData == null ? null : Convert.ToBase64String(b.ImageData), b.OpenLibraryCoverId,
            favorites.FirstOrDefault(f => f.Id == b.Id)?.Grade, best?.Id == b.Id ? best.Value.Match : null));
        return new ReaderDna(completed, favorites.Length,
            traits.Select(t => new ReaderTrait(DnaTrait.Keys[t.Index], t.Count, t.Total,
                t.Examples.Where(cards.ContainsKey).Select(id => cards[id]).ToArray())).ToArray(),
            best.HasValue && cards.TryGetValue(best.Value.Id, out var card) ? card : null);
    }

    public async Task<BookDna> Handle(GetBookDna request, CancellationToken ct)
    {
        var book = await db.Books.Where(b => b.Id == request.BookId)
            .Select(b => new
            {
                Analysis = db.CurrentAnalyses().SingleOrDefault(a => a.BookId == b.Id),
                FinishedId = db.Finished(request.UserId).Where(f => f.BookId == b.Id).Select(f => (Guid?)f.Id)
                    .SingleOrDefault()
            }).AsNoTracking().SingleOrDefaultAsync(ct);
        if (book == null)
        {
            return null;
        }

        var feedback = book.FinishedId == null ? null : await db.BookImpressions
            .Where(i => i.ActiveBookId == book.FinishedId)
            .Select(i => new DnaFeedback(i.Liked, i.Pace, i.Mood)).SingleOrDefaultAsync(ct);
        var traits = book.Analysis?.Traits() ?? [];
        int? match = null;
        string[] shared = [];
        if (traits.Length > 0)
        {
            var favorites = await Favorites(request.UserId, ct);
            var counts = Counts(favorites.Where(f => f.Id != request.BookId).ToArray());
            var scores = book.Analysis.Scores;
            match = Match(counts, scores);
            shared = Enumerable.Range(0, counts.Length).Where(i => counts[i] > 0 && scores[i] >= Strong)
                .OrderByDescending(i => counts[i]).Take(2).Select(i => DnaTrait.Keys[i]).ToArray();
        }

        return new BookDna(match, traits, feedback, book.FinishedId.HasValue, shared, request.UserId);
    }

    private Task<DnaFavorite[]> Favorites(Guid user, CancellationToken ct) =>
        (from b in db.Finished(user)
         join o in db.BookOpinions on b.BookId equals o.BookId
         where o.UserId == user && o.Grade >= 4
         join a in db.CurrentAnalyses() on b.BookId equals a.BookId into analyses
         from a in analyses.DefaultIfEmpty()
         join f in db.BookImpressions on b.Id equals f.ActiveBookId into feedback
         from f in feedback.DefaultIfEmpty()
         orderby o.Grade descending, b.BookId
         select new DnaFavorite(b.BookId, o.Grade, a.Scores, f.Liked)).ToArrayAsync(ct);

    private static int[] Counts(DnaFavorite[] favorites) => Enumerable.Range(0, DnaTrait.Keys.Length)
        .Select(i => favorites.Count(f => f.Score(i) >= Strong)).ToArray();

    private static int? Match(int[] weights, int[] scores)
    {
        var total = 0;
        var sum = 0;
        for (var i = 0; i < weights.Length; i++)
        {
            if (scores[i] > 0)
            {
                total += weights[i];
                sum += weights[i] * (scores[i] - 1);
            }
        }

        // Do not infer a match from a small fraction of the reader's preferences.
        return total == 0 || total * 2 < weights.Sum() ? null : (int)Math.Round(25d * sum / total);
    }

    private async Task<(Guid Id, int Match)?> Recommend(Guid user, int top, int[] counts, CancellationToken ct)
    {
        var candidates = await db.CurrentAnalyses().Where(a => a.Scores[top] >= Strong &&
                !a.Book.ActiveBooks.Any(b => b.UserId == user) && !a.Book.BookOpinions.Any(o => o.UserId == user))
            .OrderByDescending(a => a.Book.TimeOfCreation).ThenBy(a => a.BookId)
            .Select(a => new { a.BookId, a.Scores }).Take(100).ToListAsync(ct);
        var best = candidates.Select(a => new { a.BookId, Match = Match(counts, a.Scores) })
            .Where(a => a.Match >= 60).MaxBy(a => a.Match);
        return best == null ? null : (best.BookId, best.Match.Value);
    }
}
