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

internal sealed class GetUserSummariesHandler(BookActivityContext db)
    : IRequestHandler<GetUserSummaries, IReadOnlyDictionary<Guid, UserSummary>>
{
    public async Task<IReadOnlyDictionary<Guid, UserSummary>> Handle(GetUserSummaries request,
        CancellationToken cancellationToken)
    {
        var viewerId = request.ViewerId;
        return await db.Users.Where(u => request.Keys.Contains(u.Id)).Select(u => new
        {
            u.Id,
            Summary = new UserSummary(
                u.Subscribers.Count, u.Subscriptions.Count, u.BookOpinions.Count(), u.ActiveBooks.Count,
                u.ActiveBooks.Count(book => book.ReadingFraction >= 1 || book.ReadingNumber > 1),
                viewerId != null && viewerId != u.Id && u.Subscribers.Any(s => s.UserIdWhoSubscribed == viewerId),
                viewerId != null && viewerId != u.Id && u.Subscriptions.Any(s => s.SubscribedUserId == viewerId))
        }).ToDictionaryAsync(u => u.Id, u => u.Summary, cancellationToken);
    }
}
