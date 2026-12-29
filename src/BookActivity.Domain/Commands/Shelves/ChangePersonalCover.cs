using System;
using BookActivity.Domain.Commands.Feed;
using MediatR;
using Microsoft.AspNetCore.Http;

namespace BookActivity.Domain.Commands.Shelves;

public sealed record ChangePersonalCover(Guid UserId, Guid BookId, IFormFile Image, bool Remove = false)
    : IRequest<PostError?>;
