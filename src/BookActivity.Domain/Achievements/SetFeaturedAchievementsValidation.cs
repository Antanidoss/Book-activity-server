using FluentValidation;
using System;
using System.Linq;

namespace BookActivity.Domain.Achievements;

public sealed class SetFeaturedAchievementsValidation : AbstractValidator<SetFeaturedAchievements>
{
    public SetFeaturedAchievementsValidation()
    {
        RuleFor(request => request.Ids)
            .Cascade(CascadeMode.Stop)
            .NotNull()
            .Must(ids => ids.Length <= SetFeaturedAchievements.Limit)
            .Must(ids => ids.All(id => !string.IsNullOrWhiteSpace(id)))
            .Must(ids => ids.Distinct(StringComparer.Ordinal).Count() == ids.Length);
    }
}
