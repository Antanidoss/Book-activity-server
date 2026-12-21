using System;

namespace BookActivity.Domain.Dna;

public sealed class BookImpression
{
    public Guid ActiveBookId
    {
        get; init;
    }
    public string[] Liked
    {
        get; set;
    }
    public string Pace
    {
        get; set;
    }
    public string Mood
    {
        get; set;
    }
}
