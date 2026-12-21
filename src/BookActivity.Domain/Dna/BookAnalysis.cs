using BookActivity.Domain.Models;
using System;
using System.Linq;
using System.Collections.Generic;

namespace BookActivity.Domain.Dna;

public sealed class BookAnalysis
{
    public Guid BookId
    {
        get; init;
    }
    public Book Book
    {
        get; init;
    }
    public DateTime? SourceUpdatedAt
    {
        get; private set;
    }
    public DateTime? RetryAfter
    {
        get; set;
    }

    // Persisted positions follow DnaTrait.Keys. Zero means unknown.
    public int[] Scores { get; private set; } = [];
    public string[] Reasons { get; private set; } = [];

    public void Complete(DateTime sourceUpdatedAt, DnaTrait[] traits)
    {
        var byKey = traits.ToDictionary(t => t.Key);
        Scores = DnaTrait.Keys.Select(key => byKey.GetValueOrDefault(key)?.Score ?? 0).ToArray();
        Reasons = DnaTrait.Keys.Select(key => byKey.GetValueOrDefault(key)?.Reason ?? "").ToArray();
        SourceUpdatedAt = sourceUpdatedAt;
        RetryAfter = null;
    }

    public DnaTrait[] Traits() => DnaTrait.Keys
        .Select((key, i) => new DnaTrait(key, Scores[i], Reasons[i]))
        .Where(t => t.Score > 0).OrderByDescending(t => t.Score).ToArray();
}
