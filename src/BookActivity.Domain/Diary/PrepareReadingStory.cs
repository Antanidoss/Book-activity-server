using BookActivity.Domain.Commands.Feed;
using MediatR;
using Microsoft.AspNetCore.Http;
using System;

namespace BookActivity.Domain.Diary;

public sealed record PrepareReadingStory(IFormFile Image) : IRequest<(Guid Key, PostError Error)>
{
    public const int MaxBytes = 5 * 1024 * 1024;
}
