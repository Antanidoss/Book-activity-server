using System;

namespace BookActivity.Domain.Models;

public sealed class PublicEdition
{
    public Guid Id
    {
        get; init;
    }

    public string Source
    {
        get; init;
    }

    public byte[] Content
    {
        get; init;
    }
}
