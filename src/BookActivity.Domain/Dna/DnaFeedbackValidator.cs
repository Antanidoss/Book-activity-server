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
            (input.Ratings == null || input.Ratings.All(r => ReadingStyle.Keys.Contains(r.Key) &&
                r.Value >= 1 && r.Value <= 5)) &&
            (input.Liked.Length > 0 || input.Pace != null || input.Mood != null || input.Ratings != null));
    }
}
