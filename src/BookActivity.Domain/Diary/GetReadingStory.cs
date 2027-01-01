using MediatR;
using System;

namespace BookActivity.Domain.Diary;

public sealed record GetReadingStory(Guid Key) : IRequest<byte[]>;
