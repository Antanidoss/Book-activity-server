using BookActivity.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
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
        var inProgress = favorites.Count(f => f.InProgress);
        var topics = favorites.SelectMany(f => (f.TagKeys ?? []).Select(key => new { Key = key, f.Weight }))
            .GroupBy(t => t.Key).OrderByDescending(group => group.Sum(t => t.Weight))
            .ThenBy(group => group.Key, StringComparer.Ordinal).Take(BookTag.Limit).Select(group => group.Key).ToArray();
        var interests = await db.TagNamesAsync(topics, ct);
        var weights = Weights(favorites);
        var traits = Enumerable.Range(0, weights.Length).Where(i => weights[i] > 0)
            .Select(i => new
            {
                Index = i,
                Count = favorites.Count(f => f.Score(i) >= Strong),
                Total = favorites.Count(f => f.Score(i) > 0),
                Examples = favorites.Where(f => f.Score(i) >= Strong).Take(2).Select(f => f.Id).ToArray()
            })
            .OrderByDescending(t => weights[t.Index]).ThenBy(t => t.Total).ToArray();
        var groups = traits.GroupBy(t => DnaTrait.GroupOf(t.Index)).ToArray();
        var recommendations = new Dictionary<string, (Guid Id, int Match)>();
        var ids = traits.SelectMany(t => t.Examples).ToHashSet();
        foreach (var group in groups)
        {
            var best = await Recommend(user, group.First().Index, weights, ct);
            if (best.HasValue)
            {
                recommendations.Add(group.Key, best.Value);
                ids.Add(best.Value.Id);
            }
        }

        var suggestion = await RecommendStyle(user, favorites, ids, ct);
        if (suggestion.HasValue)
        {
            ids.Add(suggestion.Value.Id);
        }

        if (ids.Count == 0)
        {
            return new ReaderDna(completed, favorites.Length, inProgress, [], interests, null);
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
            favorites.FirstOrDefault(f => f.Id == b.Id)?.Grade, null));
        var sections = groups.Select(group =>
        {
            var sectionTraits = group.Select(t => new ReaderTrait(DnaTrait.Keys[t.Index], t.Count, t.Total,
                t.Examples.Where(cards.ContainsKey).Select(id => cards[id]).ToArray())).ToArray();
            var recommendation = recommendations.TryGetValue(group.Key, out var best) &&
                cards.TryGetValue(best.Id, out var card) ? card with
                {
                    Match = best.Match
                } : null;
            return new ReaderDnaSection(group.Key, sectionTraits, recommendation);
        }).ToArray();
        var styleBook = suggestion is { } style && cards.TryGetValue(style.Id, out var recommended)
            ? recommended with
            {
                Match = style.Match
            } : null;
        return new ReaderDna(completed, favorites.Length, inProgress, sections, interests, styleBook);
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

        var impression = book.FinishedId == null ? null : await db.BookImpressions.AsNoTracking()
            .SingleOrDefaultAsync(i => i.ActiveBookId == book.FinishedId, ct);
        var traits = book.Analysis?.Traits() ?? [];
        var groups = book.Analysis?.StyleGroups ?? (traits.Length == 0 ? [] : DnaTrait.GroupsFor(book.Analysis.Scores));
        var nonfiction = groups.Any(g => g != "fiction");
        var favorites = traits.Length > 0 || nonfiction
            ? (await Favorites(request.UserId, ct)).Where(f => f.Id != request.BookId).ToArray()
            : [];
        int? match = null;
        string[] shared = [];
        if (traits.Length > 0)
        {
            var weights = Weights(favorites);
            var scores = book.Analysis.Scores;
            match = Match(weights, scores);
            shared = Enumerable.Range(0, weights.Length).Where(i => weights[i] > 0 && scores[i] >= Strong)
                .OrderByDescending(i => weights[i]).Take(2).Select(i => DnaTrait.Keys[i]).ToArray();
        }

        ReadingAxis[] axes = book.Analysis?.StyleGroups == null ? null : [];
        int? styleMatch = null;
        if (nonfiction && axes != null)
        {
            var ids = favorites.Select(f => f.Id).Append(request.BookId).ToArray();
            var consensus = await db.ConsensusAsync(ids, ct);
            var style = new ReadingStyle(groups, book.Analysis.StyleScores, book.Analysis.Formats);
            axes = style.Axes(consensus.GetValueOrDefault(request.BookId));
            styleMatch = new StylePreferences(favorites, consensus).Match(axes);
        }

        return new BookDna(match, traits, impression?.Feedback(request.IncludeRatings), book.FinishedId.HasValue,
            shared, request.UserId, groups, axes, nonfiction ? book.Analysis.Formats ?? [] : [], styleMatch);
    }

    private Task<DnaFavorite[]> Favorites(Guid user, CancellationToken ct) =>
        (from o in db.BookOpinions
         where o.UserId == user && o.Grade >= 4
         join finished in db.Finished(user) on o.BookId equals finished.BookId into completed
         from b in completed.DefaultIfEmpty()
         where b != null || db.ActiveBooks.Any(copy =>
             copy.UserId == user && copy.BookId == o.BookId && copy.ReadingFraction > 0)
         join a in db.CurrentAnalyses() on o.BookId equals a.BookId into analyses
         from a in analyses.DefaultIfEmpty()
         join f in db.BookImpressions on b.Id equals f.ActiveBookId into feedback
         from f in feedback.DefaultIfEmpty()
         orderby b == null, o.Grade descending, o.BookId
         select new DnaFavorite(o.BookId, o.Grade, a.Scores, f.Liked, b == null, a.TagKeys,
             a.StyleGroups, a.StyleScores, f.StyleRatings)).ToArrayAsync(ct);

    private static int[] Weights(DnaFavorite[] favorites) => Enumerable.Range(0, DnaTrait.Keys.Length)
        .Select(i => favorites.Sum(f => f.Score(i) >= Strong ? f.Weight : 0)).ToArray();

    private static int? Match(int[] weights, int[] scores)
    {
        var relevant = 0;
        var total = 0;
        var sum = 0;
        foreach (var i in DnaTrait.GroupsFor(scores).SelectMany(group => DnaTrait.Indices[group]))
        {
            relevant += weights[i];
            if (scores[i] > 0)
            {
                total += weights[i];
                sum += weights[i] * (scores[i] - 1);
            }
        }

        // Do not infer a match from a small fraction of the reader's preferences.
        return total == 0 || total * 2 < relevant ? null : (int)Math.Round(25d * sum / total);
    }

    private async Task<(Guid Id, int Match)?> RecommendStyle(Guid user, DnaFavorite[] favorites,
        HashSet<Guid> excluded, CancellationToken ct)
    {
        var ids = favorites.Where(f => f.StyleGroups?.Any(g => g != "fiction") == true).Select(f => f.Id).ToArray();
        var preferences = new StylePreferences(favorites, await db.ConsensusAsync(ids, ct));
        if (!preferences.HasData)
        {
            return null;
        }

        var candidates = await db.CurrentAnalyses().Where(a =>
                a.StyleGroups != null && (a.StyleGroups.Length > 1 ||
                    (a.StyleGroups.Length == 1 && a.StyleGroups[0] != "fiction")) && !excluded.Contains(a.BookId) &&
                !a.Book.ActiveBooks.Any(b => b.UserId == user) && !a.Book.BookOpinions.Any(o => o.UserId == user))
            .OrderByDescending(a => a.Book.TimeOfCreation).ThenBy(a => a.BookId)
            .Select(a => new { a.BookId, Style = new ReadingStyle(a.StyleGroups, a.StyleScores, a.Formats) })
            .Take(100).ToListAsync(ct);
        var consensus = await db.ConsensusAsync(candidates.Select(a => a.BookId).ToArray(), ct);
        var best = candidates.Select(a => new
        {
            a.BookId,
            Match = preferences.Match(a.Style.Axes(consensus.GetValueOrDefault(a.BookId)))
        }).Where(a => a.Match >= 60).MaxBy(a => a.Match);
        return best == null ? null : (best.BookId, best.Match.Value);
    }

    private async Task<(Guid Id, int Match)?> Recommend(Guid user, int top, int[] weights, CancellationToken ct)
    {
        var candidates = await db.CurrentAnalyses().Where(a => a.Scores[top] >= Strong &&
                !a.Book.ActiveBooks.Any(b => b.UserId == user) && !a.Book.BookOpinions.Any(o => o.UserId == user))
            .OrderByDescending(a => a.Book.TimeOfCreation).ThenBy(a => a.BookId)
            .Select(a => new { a.BookId, a.Scores }).Take(100).ToListAsync(ct);
        var best = candidates.Select(a => new { a.BookId, Match = Match(weights, a.Scores) })
            .Where(a => a.Match >= 60).MaxBy(a => a.Match);
        return best == null ? null : (best.BookId, best.Match.Value);
    }
}
