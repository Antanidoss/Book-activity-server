using System;
using System.Text.Json.Serialization;

namespace BookActivity.Domain.Commands.Feed;

public sealed record PostCommentItem(
    Guid Id, Guid UserId, string UserName, Guid? ParentId, string Text, DateTime CreatedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string AvatarDataBase64,
    int LikesCount, bool HasLike)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string AvatarUrl
    {
        get; init;
    }
}
