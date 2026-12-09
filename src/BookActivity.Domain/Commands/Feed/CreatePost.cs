using System;
using MediatR;
using Microsoft.AspNetCore.Http;

namespace BookActivity.Domain.Commands.Feed;

public sealed record CreatePost(Guid UserId, string Title, string Preview, string Content, Guid[] BookIds = null,
    IFormFile[] Images = null, int? CoverIndex = null) : IRequest<bool>
{
    public const int MaxImages = 4;
    public const int MaxImageBytes = 5 * 1024 * 1024;
    public const int InvalidPostErrorCode = 4007;
}
