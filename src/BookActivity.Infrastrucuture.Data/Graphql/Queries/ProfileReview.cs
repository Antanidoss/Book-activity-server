using System;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

public sealed class ProfileReview
{
    public Guid Id
    {
        get; init;
    }

    public float Grade
    {
        get; init;
    }

    public string Description
    {
        get; init;
    }

    public Guid BookId
    {
        get; init;
    }

    public string BookTitle
    {
        get; init;
    }

    public string BookCoverUrl
    {
        get; init;
    }

    public Task<string> GetBookImageDataBase64(BookImageDataLoader loader, CancellationToken ct) =>
        loader.LoadAsync(BookId, ct);

    public int? BookOpenLibraryCoverId
    {
        get; init;
    }
}
