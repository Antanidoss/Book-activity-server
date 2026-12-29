using BookActivity.Domain.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BookActivity.Domain.Dna;

public sealed class BookAnalysis
{
    public const int CurrentVersion = 1;

    public int AnalysisVersion
    {
        get; private set;
    }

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

    // Null queues older analyses for tagging. An empty array is a completed analysis.
    public string[] TagKeys
    {
        get; private set;
    }

    // Subset of TagKeys. Null means the older analysis did not distinguish genres from topics.
    public string[] GenreKeys
    {
        get; private set;
    }

    public string[] StyleGroups
    {
        get; private set;
    }
    public int[] StyleScores
    {
        get; private set;
    }
    public string[] Formats
    {
        get; private set;
    }

    public void Complete(DateTime sourceUpdatedAt, DnaTrait[] traits, string[] tagKeys = null,
        ReadingStyle style = null, string[] genreKeys = null)
    {
        StyleGroups = style?.Groups;
        StyleScores = style?.Scores;
        Formats = style?.Formats;
        RetryAfter = null;
        var current = SourceUpdatedAt != null && Scores.Length == DnaTrait.Keys.Length &&
            Reasons.Length == DnaTrait.Keys.Length;
        if (!current || TagKeys == null)
        {
            TagKeys = tagKeys;
            GenreKeys = genreKeys;
        }

        if (current && AnalysisVersion == CurrentVersion)
        {
            var previous = DnaTrait.GroupsFor(Scores);
            if (StyleGroups is { Length: 0 })
            {
                StyleGroups = previous;
            }

            // Keep existing traits only if they belong to the new classification.
            if (StyleGroups == null || (previous.Length > 0 && previous.All(StyleGroups.Contains)))
            {
                return;
            }
        }

        AnalysisVersion = CurrentVersion;
        var byKey = traits.ToDictionary(t => t.Key);
        Scores = DnaTrait.Keys.Select(key => byKey.GetValueOrDefault(key)?.Score ?? 0).ToArray();
        Reasons = DnaTrait.Keys.Select(key => byKey.GetValueOrDefault(key)?.Reason ?? "").ToArray();
        SourceUpdatedAt = sourceUpdatedAt;
    }

    public DnaTrait[] Traits() => DnaTrait.Keys
        .Select((key, i) => new DnaTrait(key, Scores[i], Reasons[i]))
        .Where(t => t.Score > 0).OrderByDescending(t => t.Score).ToArray();
}
