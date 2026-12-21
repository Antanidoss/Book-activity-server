namespace BookActivity.Domain.Dna;

public sealed record ReaderDna(int Completed, int Favorites, ReaderTrait[] Traits, DnaBook Recommendation);
