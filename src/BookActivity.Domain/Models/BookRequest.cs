using System;

namespace BookActivity.Domain.Models;

public sealed class BookRequest
{
    public const int MaxAuthorLength = 200;

    public Guid Id { get; init; } = Guid.NewGuid();

    public Guid UserId
    {
        get; init;
    }

    public DateTime SubmittedAt { get; init; } = DateTime.UtcNow;

    public string Title
    {
        get; init;
    }

    public string Author
    {
        get; init;
    }

    public string Isbn
    {
        get; init;
    }
}
