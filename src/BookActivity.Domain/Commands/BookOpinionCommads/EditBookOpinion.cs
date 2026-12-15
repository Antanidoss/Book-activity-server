using System;

namespace BookActivity.Domain.Commands.BookOpinionCommads;

public sealed class EditBookOpinion(Guid id, Guid userId, float? grade, string description) : Command
{
    public Guid Id { get; } = id;

    public Guid UserId { get; } = userId;

    public float? Grade { get; } = grade;

    public string Description { get; } = description;
}
