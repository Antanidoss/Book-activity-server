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
                b.Description != OpenLibraryCatalogImporter.MissingDescription &&
                b.Description != OpenLibraryCatalogImporter.LegacyMissingDescription &&
                b.Description.Trim() != "" &&
                !db.CurrentAnalyses().Any(a => a.BookId == b.Id) &&
                !db.BookAnalyses.Any(a => a.BookId == b.Id && a.RetryAfter > now))
            .OrderByDescending(b => b.BookOpinions.Any(o => o.Grade >= 4))
            .ThenByDescending(b => b.ActiveBooks.Any())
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
        var traits = await analyzer.AnalyzeAsync(book.Title, book.Authors, book.Description, book.Categories, ct);
        analysis.Complete(book.TimeOfUpdate, traits);
        await db.SaveChangesAsync(ct);
        return true;
    }
}
