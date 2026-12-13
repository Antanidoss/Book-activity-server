using System.Text.RegularExpressions;
using BookActivity.Shared.Models;
using FluentValidation.Results;

namespace BookActivity.Domain.Commands.AppUserCommands;

internal static class ProfileValidation
{
    public static ValidationResult Validate(AppUserCommand request)
    {
        var result = new ValidationResult();
        if (request.Nickname == null || !Regex.IsMatch(request.Nickname, @"\A[A-Za-z0-9_]{3,40}\z"))
        {
            result.Errors.Add(new ValidationFailure(nameof(request.Nickname), "Invalid nickname")
            {
                ErrorCode = ((int)ApiErrorCode.InvalidNickname).ToString()
            });
        }

        if (request.Name?.Length > 100 || request.LastName?.Length > 100)
        {
            result.Errors.Add(new ValidationFailure(nameof(request.Name), "Name is too long"));
        }

        return result;
    }
}
