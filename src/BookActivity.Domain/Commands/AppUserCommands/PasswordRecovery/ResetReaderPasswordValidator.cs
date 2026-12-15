using BookActivity.Shared.Models;
using FluentValidation;

namespace BookActivity.Domain.Commands.AppUserCommands.PasswordRecovery;

internal sealed class ResetReaderPasswordValidator : AbstractValidator<ResetReaderPassword>
{
    public ResetReaderPasswordValidator()
    {
        var invalidLink = ((int)ApiErrorCode.InvalidPasswordResetLink).ToString();
        RuleFor(input => input.UserId).NotEmpty().WithErrorCode(invalidLink);
        RuleFor(input => input.Token).Must(token => !string.IsNullOrWhiteSpace(token) && token.Length <= 2048)
            .WithErrorCode(invalidLink);
        RuleFor(input => input.Password)
            .Must(password => !string.IsNullOrWhiteSpace(password) && password.Length <= 1024)
            .WithErrorCode(((int)ApiErrorCode.InvalidNewPassword).ToString());
    }
}
