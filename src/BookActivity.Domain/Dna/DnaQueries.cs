using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Dna;

public static class DnaQueries
{
    internal static IQueryable<ActiveBook> Finished(this IDbContext db, Guid userId)
    {
        var finished = db.ActiveBooks.Where(b => b.UserId == userId &&
            (b.ReadingFraction >= 1 || db.BookReadings.Any(r => r.ActiveBookId == b.Id && r.FinishedAt != null)));
        // Completing another copy must not hide previously saved impressions.
        return finished.Where(b => b.Id == finished.Where(other => other.BookId == b.BookId)
            .OrderByDescending(other => db.BookImpressions.Any(i => i.ActiveBookId == other.Id))
            .ThenBy(other => other.TimeOfCreation).ThenBy(other => other.Id).Select(other => other.Id).First());
    }

    public static IQueryable<BookAnalysis> CurrentAnalyses(this IDbContext db) =>
        db.BookAnalyses.Where(a => a.SourceUpdatedAt != null &&
            a.Scores.Length == DnaTrait.Keys.Length && a.Reasons.Length == DnaTrait.Keys.Length);

    internal static async Task<Dictionary<Guid, int[]>> ConsensusAsync(
        this IDbContext db, Guid[] bookIds, CancellationToken ct)
    {
        if (bookIds.Length == 0)
        {
            return [];
        }

        var votes = await (from i in db.BookImpressions
                           join b in db.ActiveBooks on i.ActiveBookId equals b.Id
                           where bookIds.Contains(b.BookId) &&
                               (b.ReadingFraction >= 1 || db.BookReadings.Any(r =>
                                   r.ActiveBookId == b.Id && r.FinishedAt != null))
                           orderby b.TimeOfCreation, b.Id
                           select new
                           {
                               b.BookId,
                               b.UserId,
                               i.StyleRatings
                           }).ToListAsync(ct);

        // Match Finished() even when the selected copy has had its ratings cleared.
        return votes.DistinctBy(v => (v.BookId, v.UserId)).Where(v => v.StyleRatings != null)
            .GroupBy(v => v.BookId)
            .ToDictionary(g => g.Key, g => ReadingStyle.Consensus(g.Select(v => v.StyleRatings)));
    }

    public static async Task<string[]> TagNamesAsync(this IDbContext db, string[] keys, CancellationToken ct)
    {
        if (keys == null || keys.Length == 0)
        {
            return [];
        }

        var names = await db.BookTags.Where(t => keys.Contains(t.Key))
            .ToDictionaryAsync(t => t.Key, t => t.Name, ct);
        return keys.Where(names.ContainsKey).Select(key => names[key]).ToArray();
    }
}
