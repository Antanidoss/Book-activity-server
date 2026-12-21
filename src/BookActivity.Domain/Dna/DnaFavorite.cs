using System;
using System.Linq;

namespace BookActivity.Domain.Dna;

internal sealed record DnaFavorite(Guid Id, float Grade, int[] Scores, string[] Liked)
{
    public int Score(int index) => Liked?.Contains(DnaTrait.Keys[index]) == true ? 5 : Scores?[index] ?? 0;
}
