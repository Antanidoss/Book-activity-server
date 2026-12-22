using System;
using System.Collections.Generic;
using System.Linq;

namespace BookActivity.Domain.Dna;

internal sealed class StylePreferences
{
    private const int MinimumShared = 2;
    private readonly List<(int Weight, Dictionary<string, int> Scores)> _books = [];

    public StylePreferences(DnaFavorite[] favorites, Dictionary<Guid, int[]> consensus)
    {
        foreach (var favorite in favorites.Where(f => f.StyleGroups != null))
        {
            var style = new ReadingStyle(favorite.StyleGroups, favorite.StyleScores, []);
            var scores = style.Axes(consensus.GetValueOrDefault(favorite.Id)).ToDictionary(a => a.Key, a => a.Score);
            for (var i = 0; i < ReadingStyle.Keys.Length; i++)
            {
                var key = ReadingStyle.Keys[i];
                var own = favorite.StyleRatings?.ElementAtOrDefault(i) ?? 0;
                if (own is >= 1 and <= 5 && ReadingStyle.Supports(style.Groups, key))
                {
                    scores[key] = own;
                }
            }

            if (scores.Count >= MinimumShared)
            {
                _books.Add((favorite.Weight, scores));
            }
        }
    }

    public bool HasData => _books.Count > 0;

    public int? Match(ReadingAxis[] axes)
    {
        if (axes.Length < MinimumShared)
        {
            return null;
        }

        var weight = 0;
        double total = 0;
        foreach (var book in _books)
        {
            var distance = 0;
            var shared = 0;
            foreach (var axis in axes)
            {
                if (book.Scores.TryGetValue(axis.Key, out var value))
                {
                    distance += Math.Abs(axis.Score - value);
                    shared++;
                }
            }

            if (shared >= MinimumShared)
            {
                // Each favorite has the same influence regardless of how many axes are known.
                total += book.Weight * (100 - 25d * distance / shared);
                weight += book.Weight;
            }
        }

        return weight == 0 ? null : (int)Math.Round(total / weight);
    }
}
