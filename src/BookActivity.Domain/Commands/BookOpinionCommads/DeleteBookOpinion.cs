using System;

namespace BookActivity.Domain.Commands.BookOpinionCommads;

public sealed class DeleteBookOpinion(Guid id, Guid userId) : Command
{
    public Guid Id { get; } = id;

    public Guid UserId { get; } = userId;
}
