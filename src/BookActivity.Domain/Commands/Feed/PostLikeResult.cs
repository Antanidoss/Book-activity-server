using System;
using MediatR;

namespace BookActivity.Domain.Commands.Feed;

public sealed record PostLikeResult(int Count, bool Liked);
