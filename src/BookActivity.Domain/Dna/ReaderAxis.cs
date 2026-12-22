namespace BookActivity.Domain.Dna;

public sealed record ReaderAxis(string Key, int Score, int Total, DnaBook[] Examples);
