using BookActivity.Domain.Models;
using Microsoft.EntityFrameworkCore;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace BookActivity.Infrastructure.Data.EF;

public static class CatalogPreviews
{
    private static readonly byte[] Placeholder = File.ReadAllBytes(
        Path.Combine(AppContext.BaseDirectory, "Images", "catalog-placeholder.png"));

    // Empty means the bundled cover. Null keeps the normal image fallback for unsupported sources.
    internal static string Create(byte[] image) =>
        image.AsSpan().SequenceEqual(Placeholder) ? string.Empty : CoverThumbnail.Preview(image);

    public static async Task BackfillAsync(BookActivityContext db)
    {
        var missing = db.Books.Where(b => b.CoverPreview == null &&
            b.OpenLibraryCoverId == null && b.GoogleCoverIsbn == null);
        await missing.Where(b => b.ImageData == Placeholder)
            .ExecuteUpdateAsync(update => update.SetProperty(b => b.CoverPreview, string.Empty));

        Guid? cursor = null;
        while (true)
        {
            var batch = await missing.Where(b => cursor == null || b.Id.CompareTo(cursor.Value) > 0)
                .OrderBy(b => b.Id).Take(12)
                .Select(b => new { b.Id, b.ImageData, b.TimeOfUpdate }).ToArrayAsync();
            if (batch.Length == 0)
            {
                return;
            }

            foreach (var book in batch)
            {
                var preview = Create(book.ImageData);
                if (preview != null)
                {
                    await missing.Where(b => b.Id == book.Id && b.TimeOfUpdate == book.TimeOfUpdate)
                        .ExecuteUpdateAsync(update => update.SetProperty(b => b.CoverPreview, preview));
                }
            }

            cursor = batch[^1].Id;
        }
    }
}
