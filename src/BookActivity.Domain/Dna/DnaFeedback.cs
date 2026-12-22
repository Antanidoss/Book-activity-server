using System.Collections.Generic;

namespace BookActivity.Domain.Dna;

public sealed record DnaFeedback(string[] Liked, string Pace, string Mood, Dictionary<string, int> Ratings = null);
