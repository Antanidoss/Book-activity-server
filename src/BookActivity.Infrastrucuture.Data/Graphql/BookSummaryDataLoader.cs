using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Infrastructure.Data.EF;
using GreenDonut;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MediatR;

namespace BookActivity.Infrastructure.Data.Graphql;

public sealed class BookSummaryDataLoader(IBatchScheduler scheduler, IServiceScopeFactory scopes)
    : BatchDataLoader<BookSummaryKey, BookSummary>(scheduler, new DataLoaderOptions())
{
    protected override async Task<IReadOnlyDictionary<BookSummaryKey, BookSummary>> LoadBatchAsync(
        IReadOnlyList<BookSummaryKey> keys, CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<ISender>();
        return await mediator.Send(new GetBookSummaries(keys), cancellationToken);
    }
}
