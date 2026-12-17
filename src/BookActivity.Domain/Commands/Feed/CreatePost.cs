using System;
using MediatR;
using Microsoft.AspNetCore.Http;

namespace BookActivity.Domain.Commands.Feed;

public sealed record CreatePost(Guid UserId, string Title, string Preview, string Content, Guid[] BookIds = null,
    IFormFile[] Images = null, IFormFile Cover = null, Guid? ExpectedUserId = null) : IRequest<PostError>
{
    public const int MaxImages = 20;
    public const int MaxImageBytes = 5 * 1024 * 1024;
}
