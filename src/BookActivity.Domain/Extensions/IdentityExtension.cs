using FluentValidation.Results;
using BookActivity.Shared.Models;
using Microsoft.AspNetCore.Identity;
using System.Linq;

namespace BookActivity.Domain.Extensions
{
    internal static class IdentityExtension
    {
        public static ValidationResult ToValidationResult(this IdentityResult identityResult)
        {
            return identityResult.Succeeded
                ? new ValidationResult()
                : new ValidationResult(identityResult.Errors.Select(e => new ValidationFailure(string.Empty,
                    e.Description)
                {
                    ErrorCode = e.Code is "DuplicateUserName" or "DuplicateEmail"
                        ? ((int)ApiErrorCode.DuplicateAccount).ToString()
                        : e.Code
                }));
        }
    }
}
