using System;
using HotChocolate;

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

    [GraphQLIgnore]
    public byte[] BookImageData
    {
        get; init;
    }

    public string BookImageDataBase64 => BookImageData == null ? null : Convert.ToBase64String(BookImageData);

    public int? BookOpenLibraryCoverId
    {
        get; init;
    }
}
