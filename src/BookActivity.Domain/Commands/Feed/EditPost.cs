using System;
using MediatR;

namespace BookActivity.Domain.Commands.Feed;

public sealed record EditPost(Guid Id, CreatePost Draft, int[] ImageOrder, bool RemoveCover, string Version) : IRequest<PostError?>
{
    internal static string VersionOf(DateTime timestamp) =>
        (timestamp.Ticks / 10).ToString(System.Globalization.CultureInfo.InvariantCulture);
}
