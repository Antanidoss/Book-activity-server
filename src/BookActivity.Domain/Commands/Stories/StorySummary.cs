using System;

namespace BookActivity.Domain.Commands.Stories;

public sealed record StorySummary(Guid Id, string Title, int Theme, DateTime StartsAt, DateTime EndsAt, bool Seen);
