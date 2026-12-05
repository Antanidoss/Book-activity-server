using FluentValidation;

namespace BookActivity.Api.Controllers;

public sealed class FeedListInputValidation : AbstractValidator<FeedInput>
{
    public FeedListInputValidation()
    {
        RuleFor(input => input).Must(input =>
            input.SessionId.HasValue
                && input.SessionId != Guid.Empty && (input.Exclude == null
                || input.Exclude.Length <= 200) &&
            (!input.Before.HasValue || (input.Before.Value.Kind == DateTimeKind.Utc &&
                input.Before.Value <= DateTime.UtcNow.AddMinutes(1))));
    }
}
