using System;

namespace BookActivity.Domain.Dna;

public sealed class DnaUsage
{
    public DateOnly Day
    {
        get; init;
    }
    public int Requests
    {
        get; set;
    }
}
