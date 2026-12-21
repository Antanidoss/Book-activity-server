namespace BookActivity.Domain.Dna;

public sealed record DnaTrait(string Key, int Score, string Reason)
{
    public static readonly string[] Keys =
        ["characters", "emotion", "choices", "tension", "history", "humor", "atmosphere", "style"];
}
