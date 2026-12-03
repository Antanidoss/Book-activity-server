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

public sealed record UserSummary(int Subscribers, int Subscriptions, int Opinions, int ActiveBooks, int CompletedBooks,
    bool IsSubscribed, bool IsSubscription);
internal sealed record GetUserSummaries(IReadOnlyList<Guid> Keys, Guid? ViewerId) : IRequest<IReadOnlyDictionary<Guid, UserSummary>>;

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

internal sealed class GetUserSummariesHandler(BookActivityContext db) : IRequestHandler<GetUserSummaries, IReadOnlyDictionary<Guid, UserSummary>>
{
    public async Task<IReadOnlyDictionary<Guid, UserSummary>> Handle(GetUserSummaries request, CancellationToken cancellationToken)
    {
        var viewerId = request.ViewerId;
        return await db.Users.Where(u => request.Keys.Contains(u.Id)).Select(u => new
        {
            u.Id,
            Summary = new UserSummary(
                u.Subscribers.Count, u.Subscriptions.Count, u.BookOpinions.Count(), u.ActiveBooks.Count,
                u.ActiveBooks.Count(book => book.ReadingFraction >= 1),
                viewerId != null && viewerId != u.Id && u.Subscribers.Any(s => s.UserIdWhoSubscribed == viewerId),
                viewerId != null && viewerId != u.Id && u.Subscriptions.Any(s => s.SubscribedUserId == viewerId))
        }).ToDictionaryAsync(u => u.Id, u => u.Summary, cancellationToken);
    }
}
