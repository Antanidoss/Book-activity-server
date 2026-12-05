using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Shared.Models;
using GreenDonut;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MediatR;

namespace BookActivity.Infrastructure.Data.Graphql;

public sealed class UserSummaryDataLoader(IBatchScheduler scheduler, IServiceScopeFactory scopes,
    CurrentUser currentUser = null) : BatchDataLoader<Guid, UserSummary>(scheduler, new DataLoaderOptions())
{
    protected override async Task<IReadOnlyDictionary<Guid, UserSummary>> LoadBatchAsync(
        IReadOnlyList<Guid> keys, CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<ISender>();
        return await mediator.Send(new GetUserSummaries(keys, currentUser?.Id), cancellationToken);
    }
}
