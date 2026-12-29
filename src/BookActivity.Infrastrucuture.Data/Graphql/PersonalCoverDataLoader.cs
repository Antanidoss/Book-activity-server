using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Shared.Models;
using GreenDonut;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Infrastructure.Data.Graphql;

public sealed class PersonalCoverDataLoader(IBatchScheduler scheduler, IServiceScopeFactory scopes)
    : BatchDataLoader<BookSummaryKey, string>(scheduler, new DataLoaderOptions())
{
    public Task<string> ForViewerAsync(Guid bookId, IServiceProvider services, CancellationToken ct) =>
        services.GetService<CurrentUser>() is { } viewer
            ? LoadAsync(new BookSummaryKey(bookId, viewer.Id), ct)
            : Task.FromResult<string>(null);

    protected override async Task<IReadOnlyDictionary<BookSummaryKey, string>> LoadBatchAsync(
        IReadOnlyList<BookSummaryKey> keys, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookActivityContext>();
        var userId = keys.Select(k => k.UserId).Distinct().Single();
        var ids = keys.Select(k => k.BookId).ToArray();
        var versions = await db.PersonalBookCovers.Where(c => c.UserId == userId && ids.Contains(c.BookId))
            .Select(c => new { c.BookId, c.Version })
            .ToDictionaryAsync(c => c.BookId, c => c.Version, ct);

        return keys.ToDictionary(k => k, k => versions.TryGetValue(k.BookId, out var version)
            ? $"/{PersonalBookCover.Path}/{k.BookId}/{version}" : null);
    }
}
