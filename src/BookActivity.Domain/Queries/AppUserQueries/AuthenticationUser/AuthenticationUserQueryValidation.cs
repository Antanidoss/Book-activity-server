using FluentValidation;

namespace BookActivity.Domain.Queries.AppUserQueries.AuthenticationUser;

public sealed class AuthenticationUserQueryValidation : AbstractValidator<AuthenticationUserQuery>
{
    public AuthenticationUserQueryValidation()
    {
        RuleFor(query => query.Email).Must(email => !string.IsNullOrWhiteSpace(email));
        RuleFor(query => query.Password).Must(password => !string.IsNullOrEmpty(password));
    }
}
