using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Initialization;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Api;

internal static class OpenLibraryMissingDescriptions
{
    public static IQueryable<OpenLibraryRecord> Pending(BookActivityContext db)
    {
        var yesterday = DateTime.UtcNow.AddDays(-1);
        return from record in db.OpenLibraryRecords
               join book in db.Books on record.BookId equals book.Id
               where (record.LastCheckedAt == null || record.LastCheckedAt < yesterday)
                   && (book.Description == OpenLibraryCatalogImporter.MissingDescription ||
                       book.Description == OpenLibraryCatalogImporter.LegacyMissingDescription)
               select record;
    }

    public static async Task FillAsync(BookActivityContext db, OpenLibrarySearch search, OpenLibraryTranslation translator, CancellationToken ct)
    {
        var records = await Pending(db).AsNoTracking().OrderBy(r => r.LastCheckedAt.HasValue)
            .ThenBy(r => r.LastCheckedAt).ThenBy(r => r.WorkKey).Take(12).ToListAsync(ct);
        var candidates = (await search.RefreshAsync(records, ct)).ToDictionary(c => c.WorkKey);

        foreach (var record in records)
        {
            ct.ThrowIfCancellationRequested();
            candidates.TryGetValue(record.WorkKey, out var candidate);
            if (candidate != null)
                await translator.FillAsync(db, [candidate], ct);

            if (translator.QuotaFinished)
                break;

            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var changed = 0;
            if (candidate?.Description != null)
            {
                changed = await db.Books.Where(b => b.Id == record.BookId &&
                        (b.Description == OpenLibraryCatalogImporter.MissingDescription ||
                         b.Description == OpenLibraryCatalogImporter.LegacyMissingDescription))
                    .ExecuteUpdateAsync(set => set.SetProperty(b => b.Description, candidate.Description)
                        .SetProperty(b => b.IsDescriptionMachineTranslated, candidate.ForeignDescription != null), ct);
                if (changed > 0)
                    await db.OpenLibraryRecords.Where(r => r.WorkKey == record.WorkKey)
                        .ExecuteUpdateAsync(set => set.SetProperty(r => r.SourceDescription, candidate.Description)
                            .SetProperty(r => r.TranslationOriginal, candidate.ForeignDescription), ct);
            }

            await db.OpenLibraryRecords.Where(r => r.WorkKey == record.WorkKey)
                .ExecuteUpdateAsync(set => set.SetProperty(r => r.LastCheckedAt, DateTime.UtcNow), ct);
            await transaction.CommitAsync(ct);
            if (changed > 0)
            {
                db.InvalidateBookDetails(record.BookId);
            }
        }
    }
}
