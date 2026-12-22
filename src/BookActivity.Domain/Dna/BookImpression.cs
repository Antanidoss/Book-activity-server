using System;
using System.Linq;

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
    public int[] StyleRatings
    {
        get; set;
    }

    internal DnaFeedback Feedback(bool includeRatings)
    {
        // Older forms submit the entire feedback object, including fields they cannot edit.
        var ratings = includeRatings ? ReadingStyle.Keys
            .Select((key, i) => (key, score: StyleRatings?.ElementAtOrDefault(i) ?? 0))
            .Where(r => r.score is >= 1 and <= 5).ToDictionary(r => r.key, r => r.score) : [];
        return ratings.Count == 0 && Liked.Length == 0 && Pace == null && Mood == null
            ? null : new DnaFeedback(Liked, Pace, Mood, ratings.Count == 0 ? null : ratings);
    }
}
