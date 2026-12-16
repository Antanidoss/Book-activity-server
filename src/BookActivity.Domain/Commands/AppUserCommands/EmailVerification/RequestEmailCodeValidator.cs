using System;
using System.Linq;
using System.Net.Mail;
using BookActivity.Shared.Models;
using FluentValidation;

namespace BookActivity.Domain.Commands.AppUserCommands.EmailVerification;

internal sealed class RequestEmailCodeValidator : AbstractValidator<RequestEmailCode>
{
    public RequestEmailCodeValidator()
    {
        RuleFor(x => x.Email).Must(ValidAddress).WithErrorCode(((int)ApiErrorCode.InvalidRecoveryEmail).ToString());
    }

    internal static bool ValidAddress(string email) =>
        email is { Length: > 0 and <= 256 } && !email.Any(char.IsControl) &&
        MailAddress.TryCreate(email, out var address) && address.Address == email;
}
