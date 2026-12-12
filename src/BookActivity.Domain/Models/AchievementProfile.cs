using System;

namespace BookActivity.Domain.Models;

public sealed class AchievementProfile
{
    public Guid UserId
    {
        get; set;
    }

    public string[] EarnedIds { get; set; } = Array.Empty<string>();

    public string ContributionIds { get; set; } = "{}";

    // Null uses the first four awards. An empty array deliberately hides the showcase.
    public string[] FeaturedIds
    {
        get; set;
    }
}
