using System;
using System.Collections.Generic;
using System.Linq;

namespace BookActivity.Domain.Dna;

public sealed record ReadingStyle(string[] Groups, int[] Scores, string[] Formats)
{
    // Persisted positions, independent of the original trait vector. Zero means unknown.
    public static readonly string[] Keys = ["application", "difficulty", "guidance", "illustration", "focus"];
    public static readonly string[] FormatKeys =
        ["applied", "beginner", "dialogues", "work", "exercises", "cases", "checklists", "diagrams"];
    public const int MaxFormats = 4;
    public const int MinimumReaders = 3;

    public static bool Supports(string[] groups, string key) =>
        Keys.Contains(key) && groups != null && (key == "focus"
            ? groups.Contains("business")
            : groups.Any(g => g != "fiction" && DnaTrait.Groups.ContainsKey(g)));

    internal static int[] Consensus(IEnumerable<int[]> votes)
    {
        var result = new int[Keys.Length];
        for (var i = 0; i < Keys.Length; i++)
        {
            var values = votes.Select(v => v.ElementAtOrDefault(i)).Where(s => s is >= 1 and <= 5).Order().ToArray();
            if (values.Length >= MinimumReaders)
            {
                var middle = values.Length / 2;
                result[i] = (values[middle] + values[(values.Length - 1) / 2] + 1) / 2;
            }
        }

        return result;
    }

    public ReadingAxis[] Axes(int[] consensus)
    {
        var axes = new List<ReadingAxis>();
        for (var i = 0; i < Keys.Length; i++)
        {
            if (!Supports(Groups, Keys[i]))
            {
                continue;
            }

            var readers = consensus?.ElementAtOrDefault(i) is >= 1 and <= 5;
            var score = readers ? consensus[i] : Scores?.ElementAtOrDefault(i) ?? 0;
            if (score is >= 1 and <= 5)
            {
                axes.Add(new ReadingAxis(Keys[i], score, readers ? "readers" : "ai"));
            }
        }

        return axes.ToArray();
    }
}
