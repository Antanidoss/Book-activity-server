using System;

namespace BookActivity.Domain.Models;

public sealed class EmailChallenge
{
    public string Id
    {
        get; set;
    }

    public string ProtectedCode
    {
        get; set;
    }

    public DateTimeOffset SentAt
    {
        get; set;
    }

    public int Attempts
    {
        get; set;
    }
}
