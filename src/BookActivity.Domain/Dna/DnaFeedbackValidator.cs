using FluentValidation;
using System.Linq;

namespace BookActivity.Domain.Dna;

internal sealed class DnaFeedbackValidator : AbstractValidator<SaveDnaFeedback>
{
    public DnaFeedbackValidator()
    {
        RuleFor(c => c.Input).Must(input =>
            input?.Liked != null && input.Liked.Length <= DnaTrait.Keys.Length &&
            input.Liked.All(DnaTrait.Keys.Contains) && input.Liked.Distinct().Count() == input.Liked.Length &&
            input.Pace is null or "slow" or "steady" or "fast" &&
            input.Mood is null or "light" or "sad" or "anxious" or "mixed" &&
            (input.Liked.Length > 0 || input.Pace != null || input.Mood != null));
    }
}
