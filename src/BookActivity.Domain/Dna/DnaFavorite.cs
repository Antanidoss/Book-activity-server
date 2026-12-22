using System;
using System.Linq;

namespace BookActivity.Domain.Dna;

internal sealed record DnaFavorite(Guid Id, float Grade, int[] Scores, string[] Liked, bool InProgress, string[] TagKeys)
{
    // Count in half units so a finished book always has twice the influence.
    public int Weight => InProgress ? 1 : 2;

    public int Score(int index) => Liked?.Contains(DnaTrait.Keys[index]) == true ? 5 : Scores?[index] ?? 0;
}
