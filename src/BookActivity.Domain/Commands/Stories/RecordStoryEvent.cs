using System;
using BookActivity.Domain.Models;

namespace BookActivity.Domain.Commands.Stories;

public sealed class RecordStoryEvent(Guid id, Guid userId, string name) : Command
{
    public Guid Id { get; } = id;

    public Guid UserId { get; } = userId;

    public StoryProgress? Progress
    {
        get;
    } = name switch
    {
        "view" => StoryProgress.Viewed,
        "complete" => StoryProgress.Completed,
        "click" => StoryProgress.Clicked,
        _ => null
    };
}
