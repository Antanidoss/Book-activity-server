using System.Linq;
using BookActivity.Shared.Models;
using FluentValidation;

namespace BookActivity.Domain.Commands.AppUserCommands.EmailVerification;

internal sealed class ConfirmEmailChangeValidator : AbstractValidator<ConfirmEmailChange>
{
    public ConfirmEmailChangeValidator()
    {
        RuleFor(x => x.Email).Must(RequestEmailCodeValidator.ValidAddress)
            .WithErrorCode(((int)ApiErrorCode.InvalidRecoveryEmail).ToString());
        RuleFor(x => x.Code).Must(code => code?.Length == 6 && code.All(char.IsAsciiDigit))
            .WithErrorCode(((int)ApiErrorCode.InvalidEmailCode).ToString());
    }
}
