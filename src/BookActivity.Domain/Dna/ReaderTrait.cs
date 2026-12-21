namespace BookActivity.Domain.Dna;

public sealed record ReaderTrait(string Key, int Count, int Total, DnaBook[] Examples);
