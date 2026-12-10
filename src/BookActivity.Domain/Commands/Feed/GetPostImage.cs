using System;
using BookActivity.Domain.Models;
using MediatR;

namespace BookActivity.Domain.Commands.Feed;

public sealed record GetPostImage(Guid PostId, int? Position) : IRequest<PostImage>;
