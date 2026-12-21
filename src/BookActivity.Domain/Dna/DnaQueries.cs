using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using System;
using System.Linq;

namespace BookActivity.Domain.Dna;

public static class DnaQueries
{
    internal static IQueryable<ActiveBook> Finished(this IDbContext db, Guid userId)
    {
        var finished = db.ActiveBooks.Where(b => b.UserId == userId &&
            (b.ReadingFraction >= 1 || db.BookReadings.Any(r => r.ActiveBookId == b.Id && r.FinishedAt != null)));
        // Older libraries can contain multiple copies. Keep feedback attached to the first completed copy.
        return finished.Where(b => b.Id == finished.Where(other => other.BookId == b.BookId)
            .OrderBy(other => other.TimeOfCreation).ThenBy(other => other.Id).Select(other => other.Id).First());
    }

    public static IQueryable<BookAnalysis> CurrentAnalyses(this IDbContext db) =>
        db.BookAnalyses.Where(a => a.SourceUpdatedAt != null &&
            a.Scores.Length == DnaTrait.Keys.Length && a.Reasons.Length == DnaTrait.Keys.Length);
}
