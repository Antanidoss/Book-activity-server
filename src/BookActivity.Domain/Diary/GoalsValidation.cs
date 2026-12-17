using FluentValidation;
using System;

namespace BookActivity.Domain.Diary;

public sealed class GoalsValidation : AbstractValidator<GoalsInput>
{
    public GoalsValidation(bool requireTimeZone)
    {
        RuleFor(g => g.Pages).InclusiveBetween(1, 10000);
        RuleFor(g => g.Minutes).InclusiveBetween(1, 1440);
        RuleFor(g => g.Days).InclusiveBetween(1, 7);
        RuleFor(g => g.Books).InclusiveBetween(1, 10000);
        RuleFor(g => g.TimeZone).Cascade(CascadeMode.Stop).NotEmpty().MaximumLength(100)
            .Must(id => TimeZoneInfo.TryFindSystemTimeZoneById(id, out _))
            .When(g => requireTimeZone || g.TimeZone != null);
    }
}
