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

namespace BookActivity.Infrastructure.Data.Graphql;

public sealed record UserSummary(int Subscribers, int Subscriptions, int Opinions, int ActiveBooks, int CompletedBooks,
    bool IsSubscribed, bool IsSubscription);

public sealed class UserSummaryDataLoader(IBatchScheduler scheduler, IServiceScopeFactory scopes,
    CurrentUser currentUser = null) : BatchDataLoader<Guid, UserSummary>(scheduler, new DataLoaderOptions())
{
    protected override async Task<IReadOnlyDictionary<Guid, UserSummary>> LoadBatchAsync(
        IReadOnlyList<Guid> keys, CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookActivityContext>();
        var viewerId = currentUser?.Id;
        return await db.Users.Where(u => keys.Contains(u.Id)).Select(u => new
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
