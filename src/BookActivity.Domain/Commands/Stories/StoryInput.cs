using System;
using System.Text.Json.Serialization;

namespace BookActivity.Domain.Commands.Stories;

public sealed record StoryInput(
    string Title,
    [property: JsonRequired] int Theme,
    [property: JsonRequired] int Target,
    [property: JsonRequired] DateTime? StartsAt,
    [property: JsonRequired] DateTime? EndsAt,
    StorySlide[] Slides,
    [property: JsonRequired] int Version);
