namespace BookActivity.Domain.Dna;

public sealed record ReaderDnaSection(string Group, ReaderTrait[] Traits, DnaBook Recommendation);
