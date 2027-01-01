using System;
using System.Text.Json.Serialization;

namespace BookActivity.Domain.Commands.Stories;

public sealed record StoryDetails(
    Guid Id,
    string Title,
    int Theme,
    int Target,
    DateTime? StartsAt,
    DateTime? EndsAt,
    StorySlide[] Slides,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Version);
