using System;

namespace BookActivity.Domain.Commands.Stories;

public sealed record AdminStorySummary(
    Guid Id,
    string Title,
    int Theme,
    DateTime? StartsAt,
    DateTime? EndsAt,
    int SlideCount,
    int Views,
    int Completions,
    int Clicks,
    int Version);
