using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GreenDonut;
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
