using System.Net.Mail;
using FluentValidation;

namespace BookActivity.Api.PasswordRecovery;

internal sealed class ForgotPasswordInputValidator : AbstractValidator<ForgotPasswordInput>
{
    public ForgotPasswordInputValidator()
    {
        RuleFor(input => input.Email).Cascade(CascadeMode.Stop).NotEmpty().MaximumLength(256).Must(email =>
            MailAddress.TryCreate(email, out var address) && address.Address == email &&
            !email.Any(char.IsControl));
    }
}
