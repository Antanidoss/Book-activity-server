using System.Linq;

namespace BookActivity.Domain.Dna;

public sealed record ReaderDna(
    int Completed, int Favorites, int InProgress, ReaderDnaSection[] Sections, string[] Interests,
    DnaBook StyleRecommendation)
{
    // Older clients only know the original eight fiction traits.
    public ReaderTrait[] Traits => Sections.FirstOrDefault(s => s.Group == "fiction")?.Traits ?? [];
    public DnaBook Recommendation => Sections.FirstOrDefault(s => s.Group == "fiction")?.Recommendation;
}
