using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace BookActivity.Domain.Commands.Feed;

public sealed record FeedItem(
    string Type, Guid Id, Guid UserId, string UserName, string Content, DateTime CreatedAt,
    Guid? BookId, string BookTitle, bool Following, bool Relevant, float? Grade = null)
{
    public string Title
    {
        get; set;
    }

    public string Version
    {
        get; set;
    }

    public string Preview
    {
        get; set;
    }

    public bool HasCover
    {
        get; set;
    }

    public int ImageCount
    {
        get; set;
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string AvatarUrl
    {
        get; set;
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string AvatarDataBase64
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

    public int CommentCount
    {
        get; set;
    }

    public int ViewCount
    {
        get; set;
    }

    public IReadOnlyList<FeedBook> Books { get; set; } = Array.Empty<FeedBook>();
}
