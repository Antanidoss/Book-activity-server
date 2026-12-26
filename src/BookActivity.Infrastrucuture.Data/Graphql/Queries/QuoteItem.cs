using System;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

public sealed class QuoteItem
{
    public Guid Id
    {
        get; set;
    }
    public string Note
    {
        get; set;
    }
    public Guid BookId
    {
        get; set;
    }
    public string BookTitle
    {
        get; set;
    }

    public string BookCoverUrl
    {
        get; set;
    }

    public Task<string> GetBookImageDataBase64(BookImageDataLoader loader, CancellationToken ct) =>
        loader.LoadAsync(BookId, ct);

    public int? BookOpenLibraryCoverId
    {
        get; set;
    }

    public Guid UserId
    {
        get; set;
    }
    public string UserName
    {
        get; set;
    }
    public int LikesCount
    {
        get; set;
    }
    public bool HasLike
    {
        get; set;
    }
    public Guid? ActiveBookId
    {
        get; set;
    }
    public Guid? QuoteFileVersion
    {
        get; set;
    }
    public string QuoteLocation
    {
        get; set;
    }
}
