using BookActivity.Domain.Dna;
using BookActivity.Domain.Interfaces;
using BookActivity.Initialization;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Api.Dna;

public sealed class AnalyzeBookHandler(IDbContext db, OpenAiBookAnalyzer analyzer, TimeProvider clock)
    : IRequestHandler<AnalyzeBook, bool>
{
    public async Task<bool> Handle(AnalyzeBook request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.AcquireLockAsync("dna:quota", ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var day = DateOnly.FromDateTime(now);
        var usage = await db.DnaUsage.SingleOrDefaultAsync(u => u.Day == day, ct);
        if ((usage?.Requests ?? 0) >= request.DailyLimit)
        {
            return false;
        }

        var bookId = await db.Books.Where(b =>
                !db.CurrentAnalyses().Any(a => a.BookId == b.Id &&
                    a.AnalysisVersion >= BookAnalysis.CurrentVersion && a.TagKeys != null && a.StyleScores != null) &&
                !db.BookAnalyses.Any(a => a.BookId == b.Id && a.RetryAfter > now))
            .OrderByDescending(b => b.BookOpinions.Any(o => o.Grade >= 4))
            .ThenByDescending(b => b.ActiveBooks.Any())
            .ThenByDescending(b => db.BookAnalyses.Any(a => a.BookId == b.Id &&
                a.SourceUpdatedAt != null && a.AnalysisVersion < BookAnalysis.CurrentVersion))
            .ThenByDescending(b => b.TimeOfCreation).ThenBy(b => b.Id)
            .Select(b => (Guid?)b.Id).FirstOrDefaultAsync(ct);
        if (bookId == null)
        {
            return false;
        }

        if (usage == null)
        {
            usage = new DnaUsage { Day = day };
            db.DnaUsage.Add(usage);
        }

        var analysis = await db.BookAnalyses.SingleOrDefaultAsync(a => a.BookId == bookId, ct);
        if (analysis == null)
        {
            analysis = new BookAnalysis { BookId = bookId.Value };
            db.BookAnalyses.Add(analysis);
        }

        // Reserve before HTTP so a crash or another replica cannot spend the same slot.
        usage.Requests++;
        analysis.RetryAfter = now.AddHours(1);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        var book = await db.Books.Where(b => b.Id == bookId).Select(b => new
        {
            b.TimeOfUpdate,
            b.Title,
            b.Description,
            Authors = b.BookAuthors.Select(a => (a.Author.FirstName + " " + a.Author.Surname).Trim()).ToArray(),
            Categories = b.BookCategories.Select(c => c.Category.Title).ToArray()
        }).SingleAsync(ct);
        var description = book.Description.Trim();
        if (OpenLibraryCatalogImporter.IsMissingDescription(description))
        {
            description = string.Empty;
        }

        var (traits, names, style, genres) = await analyzer.AnalyzeAsync(
            book.Title, book.Authors, description, book.Categories, ct);
        var tags = names.Select(BookTag.Parse).Where(t => t != null).DistinctBy(t => t.Key).ToArray();
        var keys = tags.Select(t => t.Key).ToArray();
        var genreKeys = genres.Select(name => BookTag.Parse(name)?.Key).Intersect(keys).ToArray();

        await using var save = await db.Database.BeginTransactionAsync(ct);
        if (keys.Length > 0)
        {
            // Concurrent workers can discover the same topic on different books.
            await db.AcquireLockAsync("dna:tags", ct);
            var known = await db.BookTags.Where(t => keys.Contains(t.Key)).Select(t => t.Key).ToArrayAsync(ct);
            db.BookTags.AddRange(tags.Where(t => !known.Contains(t.Key)));
        }

        analysis.Complete(book.TimeOfUpdate, traits, keys, style, genreKeys);
        await db.SaveChangesAsync(ct);
        await save.CommitAsync(ct);
        return true;
    }
}
