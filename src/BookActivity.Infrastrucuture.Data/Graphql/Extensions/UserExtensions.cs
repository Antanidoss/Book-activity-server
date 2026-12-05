using BookActivity.Domain.Models;
using HotChocolate;
using HotChocolate.Types;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Infrastructure.Data.Graphql.Extensions;

[ExtendObjectType(typeof(AppUser))]
public sealed class UserExtensions
{
    public async Task<int> GetSubscribersCount([Parent] AppUser user, UserSummaryDataLoader loader,
        CancellationToken ct) =>
        (await loader.LoadAsync(user.Id, ct)).Subscribers;

    public async Task<int> GetSubscriptionsCount([Parent] AppUser user, UserSummaryDataLoader loader,
        CancellationToken ct) =>
        (await loader.LoadAsync(user.Id, ct)).Subscriptions;

    public async Task<bool> GetIsSubscribed([Parent] AppUser user, UserSummaryDataLoader loader,
        CancellationToken ct) =>
        (await loader.LoadAsync(user.Id, ct)).IsSubscribed;

    public async Task<bool> GetIsSubscription([Parent] AppUser user, UserSummaryDataLoader loader,
        CancellationToken ct) =>
        (await loader.LoadAsync(user.Id, ct)).IsSubscription;

    public async Task<int> GetBookOpinionCount([Parent] AppUser user, UserSummaryDataLoader loader,
        CancellationToken ct) =>
        (await loader.LoadAsync(user.Id, ct)).Opinions;

    public async Task<int> GetActiveBookCount([Parent] AppUser user, UserSummaryDataLoader loader,
        CancellationToken ct) =>
        (await loader.LoadAsync(user.Id, ct)).ActiveBooks;

    public async Task<int> GetCompletedBookCount([Parent] AppUser user, UserSummaryDataLoader loader,
        CancellationToken ct) =>
        (await loader.LoadAsync(user.Id, ct)).CompletedBooks;

    [BindMember(nameof(AppUser.AvatarImage))]
    public string GetAvatarDataBase64([Parent] AppUser user) =>
        user.AvatarImage == null ? null : Convert.ToBase64String(user.AvatarImage);
}
