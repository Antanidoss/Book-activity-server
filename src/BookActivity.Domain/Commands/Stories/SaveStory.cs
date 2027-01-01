using System;

namespace BookActivity.Domain.Commands.Stories;

public sealed class SaveStory(Guid id, StoryInput input) : Command
{
    public Guid Id { get; } = id;

    public StoryInput Input { get; } = input;
}
