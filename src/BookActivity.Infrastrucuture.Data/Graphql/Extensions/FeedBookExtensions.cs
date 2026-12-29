using System;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Commands.Feed;
using HotChocolate;
using HotChocolate.Types;

namespace BookActivity.Infrastructure.Data.Graphql.Extensions;

[ExtendObjectType(typeof(FeedBook))]
public sealed class FeedBookExtensions
{
    public Task<string> GetPersonalCoverUrl([Parent] FeedBook book, PersonalCoverDataLoader loader,
        [Service] IServiceProvider services, CancellationToken ct) => loader.ForViewerAsync(book.Id, services, ct);

    public Task<string> GetImageDataBase64([Parent] FeedBook book, BookImageDataLoader loader, CancellationToken ct) =>
        loader.LoadAsync(book.Id, ct);
}
