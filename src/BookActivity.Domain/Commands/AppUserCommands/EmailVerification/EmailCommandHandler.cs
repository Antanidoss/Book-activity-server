using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using BookActivity.Shared.Models;
using FluentValidation.Results;
using MediatR;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using static BookActivity.Domain.Commands.AppUserCommands.EmailVerification.EmailCodes;

namespace BookActivity.Domain.Commands.AppUserCommands.EmailVerification;

internal sealed class EmailCommandHandler(IDbContext db, UserManager<AppUser> users, SignInManager<AppUser> signIn,
    EmailCodes codes, IAccountMail mail, TimeProvider clock) :
    IRequestHandler<RequestEmailCode, ValidationResult>,
    IRequestHandler<ConfirmEmailChange, ValidationResult>
{
    public async Task<ValidationResult> Handle(RequestEmailCode request, CancellationToken ct)
    {
        var address = users.NormalizeEmail(request.Email);
        var purpose = request.YandexKey == null ? Registration(address) : External(request.YandexKey);
        if (request.UserId is Guid id)
        {
            var user = await users.FindByIdAsync(id.ToString());
            if (user == null || user.IsDemo || await users.IsLockedOutAsync(user))
            {
                return Reject(ApiErrorCode.InvalidCredentials);
            }

            if (await users.HasPasswordAsync(user))
            {
                if (string.IsNullOrEmpty(request.Password) ||
                    !(await signIn.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true)).Succeeded)
                {
                    return Reject(ApiErrorCode.InvalidCredentials);
                }
            }
            else if (request.SignedInAt == null || request.SignedInAt < clock.GetUtcNow().AddMinutes(-5))
            {
                return Reject(ApiErrorCode.RecentLoginRequired);
            }

            if (user.NormalizedEmail == address)
            {
                return Reject(ApiErrorCode.EmailUnchanged);
            }

            purpose = Change(user);
        }

        if (await users.FindByEmailAsync(request.Email) != null)
        {
            return Reject(ApiErrorCode.DuplicateAccount);
        }

        var expired = clock.GetUtcNow().AddMinutes(-15);
        await db.EmailChallenges.Where(x => x.SentAt < expired).ExecuteDeleteAsync(ct);
        var code = await codes.IssueAsync(purpose, address, ct);
        if (code == null)
        {
            return Reject(ApiErrorCode.EmailCodeCooldown);
        }

        return await mail.SendCodeAsync(request.Email, code, request.UserId.HasValue, ct)
            ? new ValidationResult()
            : Reject(ApiErrorCode.EmailDeliveryFailed);
    }

    public async Task<ValidationResult> Handle(ConfirmEmailChange request, CancellationToken ct)
    {
        var address = users.NormalizeEmail(request.Email);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.AcquireLockAsync($"signup:{address}", ct);
        var user = await users.FindByIdAsync(request.UserId.ToString());
        if (user == null || user.IsDemo || await users.IsLockedOutAsync(user))
        {
            return Reject(ApiErrorCode.InvalidCredentials);
        }

        if (await users.FindByEmailAsync(request.Email) != null)
        {
            return Reject(ApiErrorCode.DuplicateAccount);
        }

        if (!await codes.ConsumeAsync(Change(user), address, request.Code, ct))
        {
            await transaction.CommitAsync(ct);
            return Reject(ApiErrorCode.InvalidEmailCode);
        }

        var previous = user.Email;
        user.Email = request.Email;
        user.EmailConfirmed = true;
        // The security stamp revokes existing sessions and outstanding password reset links.
        if (!(await users.UpdateSecurityStampAsync(user)).Succeeded)
        {
            return Reject(ApiErrorCode.InvalidEmailCode);
        }

        await transaction.CommitAsync(ct);
        await signIn.SignOutAsync();
        if (!string.IsNullOrEmpty(previous))
        {
            await mail.NotifyChangedAsync(previous, CancellationToken.None);
        }

        return new ValidationResult();
    }
}
