using BookActivity.Domain.Commands.AppUserCommands.EmailVerification;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Commands.AppUserCommands;

internal sealed class ExternalLoginHandler(UserManager<AppUser> users, SignInManager<AppUser> signIn,
    IDbContext db, EmailCodes codes, TimeProvider clock) : IRequestHandler<ExternalLogin, ApiErrorCode?>
{
    public async Task<ApiErrorCode?> Handle(ExternalLogin request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Key))
            return ApiErrorCode.ExternalLoginFailed;

        var telegram = request.Provider == TelegramAccountHandler.Provider;
        if (telegram && request.LinkUserId.HasValue && request.ExpectedStamp == null &&
            (!request.SignedInAt.HasValue || request.SignedInAt < clock.GetUtcNow().AddMinutes(-5)))
        {
            return ApiErrorCode.RecentLoginRequired;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.AcquireLockAsync(ExternalLogin.IdentityLock(request.Provider, request.Key), ct);
        var owner = await users.FindByLoginAsync(request.Provider, request.Key);
        var login = new UserLoginInfo(request.Provider, request.Key, request.Provider);

        if (request.LinkUserId is Guid id)
        {
            await db.AcquireLockAsync(ExternalLogin.ProviderLock(id, request.Provider), ct);
            var user = await users.FindByIdAsync(id.ToString());
            if (request.ExpectedStamp != null && (user == null ||
                await db.Users.AsNoTracking().Where(u => u.Id == id).Select(u => u.SecurityStamp)
                    .SingleOrDefaultAsync(ct) != request.ExpectedStamp))
            {
                return ApiErrorCode.ExternalLoginFailed;
            }

            if (user == null || await users.IsLockedOutAsync(user) || (owner != null && owner.Id != id) ||
                (telegram && (user.IsDemo || await users.IsInRoleAsync(user, "Admin"))))
            {
                return ApiErrorCode.ExternalLoginFailed;
            }

            if (owner == null && ((await users.GetLoginsAsync(user)).Any(x => x.LoginProvider == request.Provider)
                || !(await users.AddLoginAsync(user, login)).Succeeded))
                return ApiErrorCode.ExternalLoginFailed;

            await transaction.CommitAsync(ct);
            return null;
        }

        if (request.VerificationCode != null && owner != null)
        {
            return ApiErrorCode.ExternalLoginFailed;
        }

        var registering = owner == null;
        var telegramSignup = telegram && request.CreateTelegramAccount;
        if (telegram && !request.MiniApp && registering != telegramSignup)
        {
            // A signup confirmation must never sign in to an identity linked in the meantime.
            return registering ? ApiErrorCode.ExternalAccountNeedsLink : ApiErrorCode.ExternalLoginFailed;
        }

        if (registering && !telegramSignup)
        {
            if (string.IsNullOrWhiteSpace(request.Email))
                return ApiErrorCode.ExternalLoginFailed;

            await db.AcquireLockAsync($"signup:{users.NormalizeEmail(request.Email)}", ct);
            if (await users.FindByEmailAsync(request.Email) != null)
                return ApiErrorCode.ExternalAccountNeedsLink;

            if (request.Provider == "Yandex")
            {
                if (request.VerificationCode == null)
                {
                    return ApiErrorCode.ExternalEmailRequired;
                }

                if (!await codes.ConsumeAsync(EmailCodes.External(request.Key), users.NormalizeEmail(request.Email),
                    request.VerificationCode, ct))
                {
                    await transaction.CommitAsync(ct);
                    return ApiErrorCode.InvalidEmailCode;
                }
            }
        }

        if (registering)
        {
            var suffix = Guid.NewGuid().ToString("N");
            owner = telegramSignup
                ? new AppUser($"reader_{suffix[..12]}", null)
                : new AppUser($"user_{suffix}", request.Email) { EmailConfirmed = true };
            if (!(await users.CreateAsync(owner)).Succeeded || !(await users.AddLoginAsync(owner, login)).Succeeded)
                return ApiErrorCode.ExternalLoginFailed;
        }

        if ((telegram && owner.IsDemo) ||
            ((request.RejectAdmin || telegram) && await users.IsInRoleAsync(owner, "Admin")) ||
            !await signIn.CanSignInAsync(owner) || await users.IsLockedOutAsync(owner) ||
            await users.GetTwoFactorEnabledAsync(owner))
            return ApiErrorCode.ExternalLoginFailed;

        await transaction.CommitAsync(ct);
        var now = clock.GetUtcNow();
        var properties = (telegram, request.MiniApp) switch
        {
            (true, true) => LoginSession.Telegram(now, now),
            (true, false) => LoginSession.TelegramBrowser(request.RememberMe),
            _ => LoginSession.Properties(request.RememberMe)
        };

        if (registering)
        {
            properties.Items[CurrentUser.RegistrationSessionKey] = bool.TrueString;
        }

        await signIn.SignInAsync(owner, properties);
        return null;
    }
}
