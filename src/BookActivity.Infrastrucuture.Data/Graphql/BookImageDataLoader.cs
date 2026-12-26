using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Infrastructure.Data.EF;
using GreenDonut;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Infrastructure.Data.Graphql;

public sealed class BookImageDataLoader(IBatchScheduler scheduler, IServiceScopeFactory scopes)
    : BatchDataLoader<Guid, string>(scheduler, new DataLoaderOptions())
{
    protected override async Task<IReadOnlyDictionary<Guid, string>> LoadBatchAsync(
        IReadOnlyList<Guid> keys, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookActivityContext>();
        return await db.Books.Where(b => keys.Contains(b.Id))
            .Select(b => new { b.Id, b.ImageData })
            .ToDictionaryAsync(b => b.Id, b => Convert.ToBase64String(b.ImageData), ct);
    }
}
