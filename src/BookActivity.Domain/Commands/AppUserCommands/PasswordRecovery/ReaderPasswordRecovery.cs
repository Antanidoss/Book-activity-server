using System;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Models;
using BookActivity.Shared.Constants;
using BookActivity.Shared.Models;
using FluentValidation.Results;
using MediatR;
using Microsoft.AspNetCore.Identity;

namespace BookActivity.Domain.Commands.AppUserCommands.PasswordRecovery;

internal sealed class ReaderPasswordRecovery(UserManager<AppUser> users) :
    IRequestHandler<IssuePasswordResetLink, (Guid UserId, string Email, string Token)?>,
    IRequestHandler<ResetReaderPassword, ValidationResult>
{
    public async Task<(Guid UserId, string Email, string Token)?> Handle(IssuePasswordResetLink request,
        CancellationToken cancellationToken)
    {
        var user = await users.FindByEmailAsync(request.Email);
        if (!await CanRecoverAsync(user))
        {
            return null;
        }

        return (user.Id, user.Email, await users.GeneratePasswordResetTokenAsync(user));
    }

    public async Task<ValidationResult> Handle(ResetReaderPassword request, CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(request.UserId.ToString());
        if (!await CanRecoverAsync(user))
        {
            return Rejected(ApiErrorCode.InvalidPasswordResetLink);
        }

        var result = await users.ResetPasswordAsync(user, request.Token, request.Password);
        if (result.Succeeded)
        {
            return new ValidationResult();
        }

        foreach (var error in result.Errors)
        {
            if (error.Code.StartsWith("Password", StringComparison.Ordinal))
            {
                return Rejected(ApiErrorCode.InvalidNewPassword);
            }
        }

        // A concurrent reset changes the Identity concurrency stamp and consumes this link.
        return Rejected(ApiErrorCode.InvalidPasswordResetLink);
    }

    private static ValidationResult Rejected(ApiErrorCode error) => new([
        new ValidationFailure(string.Empty, error.ToString()) { ErrorCode = ((int)error).ToString() }
    ]);

    private async Task<bool> CanRecoverAsync(AppUser user) =>
        user != null && !user.IsDemo && await users.HasPasswordAsync(user) &&
        !await users.IsInRoleAsync(user, RoleNamesConstants.Admin);
}
