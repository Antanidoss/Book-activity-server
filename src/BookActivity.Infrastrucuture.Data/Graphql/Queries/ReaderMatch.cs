using BookActivity.Domain.Dna;
using BookActivity.Domain.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

internal sealed record ReaderMatch(Guid[] Common, int Close, Dictionary<Guid, float> Other, Guid[] Discoveries,
    string Category, int? Match, double Rank)
{
    internal const int High = 4;

    public static ReaderMatch Compare(Dictionary<Guid, float> myGrades, Dictionary<Guid, float> other,
        IEnumerable<Guid> finished, HashSet<Guid> shared, HashSet<Guid> known, string category,
        int[][] traits, Dictionary<Guid, int[]> scores)
    {
        var common = other.Keys.Where(shared.Contains).Union(finished)
            .OrderByDescending(id => myGrades.ContainsKey(id) && other.ContainsKey(id))
            .ThenByDescending(id => myGrades.GetValueOrDefault(id) + other.GetValueOrDefault(id))
            .ThenBy(id => id).ToArray();
        var differences = common.Where(id => myGrades.ContainsKey(id) && other.ContainsKey(id))
            .Select(id => Math.Abs(myGrades[id] - other[id])).ToArray();
        var close = differences.Count(d => d <= 1);
        var dna = other.Where(o => o.Value >= High && scores.ContainsKey(o.Key))
            .Select(o => scores[o.Key]).ToArray();
        var affinity = Affinity(differences, traits, dna);
        var discoveries = other.Where(o => o.Value >= High && !known.Contains(o.Key))
            .OrderByDescending(o => o.Value).ThenBy(o => o.Key).Take(3).Select(o => o.Key).ToArray();
        var rank = close * 3 + Math.Min(common.Length, 10) + (category == null ? 0 : 2) + affinity * 5;
        int? match = differences.Length >= 3 ? (int)Math.Round(affinity * 100) : null;

        return new ReaderMatch(common, close, other, discoveries, category, match, rank);
    }

    private static double Affinity(float[] differences, int[][] mine, int[][] theirs)
    {
        var rating = differences.Length == 0 ? 0 : 1 - differences.Average() / BookOpinion.GradeMax;
        if (mine.Length == 0 || theirs.Length == 0)
        {
            return rating;
        }

        // Derive shared traits from public ratings only. Never query another reader's private feedback.
        var common = 0;
        var total = 0;
        for (var i = 0; i < DnaTrait.Keys.Length; i++)
        {
            var left = mine.Count(scores => scores[i] >= High);
            var right = theirs.Count(scores => scores[i] >= High);
            common += Math.Min(left, right);
            total += Math.Max(left, right);
        }

        return total == 0 ? rating : (rating + (double)common / total) / 2;
    }
}
