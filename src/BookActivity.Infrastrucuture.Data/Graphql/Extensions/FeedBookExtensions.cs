using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Commands.Feed;
using HotChocolate;
using HotChocolate.Types;

namespace BookActivity.Infrastructure.Data.Graphql.Extensions;

[ExtendObjectType(typeof(FeedBook))]
public sealed class FeedBookExtensions
{
    public Task<string> GetImageDataBase64([Parent] FeedBook book, BookImageDataLoader loader, CancellationToken ct) =>
        loader.LoadAsync(book.Id, ct);
}
