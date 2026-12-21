using System;
using System.Collections.Generic;
using System.Linq;

namespace BookActivity.Domain.Dna;

public sealed record DnaTrait(string Key, int Score, string Reason)
{
    // Persisted positions are append-only. A wider vector also queues older analyses for refresh.
    public static readonly IReadOnlyDictionary<string, string[]> Groups = new Dictionary<string, string[]>
    {
        ["fiction"] = ["characters", "emotion", "choices", "tension", "history", "humor", "atmosphere", "style"],
        ["business"] = ["practice", "cases", "methods", "strategy", "psychology", "steps"],
        ["science"] = ["depth", "clarity", "research", "discoveries", "evidence"],
        ["biography"] = ["journey", "personality", "turningPoints", "era"],
        ["humanities"] = ["ideas", "arguments", "context", "perspectives"],
        ["technology"] = ["examples", "exercises", "implementation", "prerequisites"]
    };

    public static readonly string[] Keys = Groups.Values.SelectMany(keys => keys).ToArray();

    internal static readonly IReadOnlyDictionary<string, int[]> Indices = Groups.ToDictionary(
        group => group.Key, group => group.Value.Select(key => Array.IndexOf(Keys, key)).ToArray());

    internal static string GroupOf(int index) => Indices.First(group => group.Value.Contains(index)).Key;

    internal static string[] GroupsFor(int[] scores) => Indices
        .Where(group => group.Value.Any(i => scores[i] > 0)).Select(group => group.Key).ToArray();
}
