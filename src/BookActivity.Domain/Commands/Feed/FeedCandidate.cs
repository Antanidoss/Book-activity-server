using System;

namespace BookActivity.Domain.Commands.Feed;

internal sealed class FeedCandidate
{
    public string Type
    {
        get; set;
    }

    public Guid Id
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

    public string Content
    {
        get; set;
    }

    public DateTime CreatedAt
    {
        get; set;
    }

    public Guid? BookId
    {
        get; set;
    }

    public string BookTitle
    {
        get; set;
    }

    public bool Following
    {
        get; set;
    }

    public bool Relevant
    {
        get; set;
    }

    public float? Grade
    {
        get; set;
    }

    public FeedItem ToItem() => new(
        Type, Id, UserId, UserName, Content, CreatedAt, BookId, BookTitle, Following, Relevant, Grade);
}
