using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Commands.AppUserCommands;

internal sealed class UnlinkLoginHandler(IDbContext db, UserManager<AppUser> users, SignInManager<AppUser> signIn,
    IConfiguration configuration) : IRequestHandler<UnlinkLogin, ApiErrorCode?>
{
    public async Task<ApiErrorCode?> Handle(UnlinkLogin request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Serialize removals across providers so concurrent requests cannot remove the last two methods.
        await db.AcquireLockAsync($"unlink:{request.UserId}", ct);
        var user = await users.FindByIdAsync(request.UserId.ToString());
        if (user == null)
        {
            return ApiErrorCode.ExternalLoginFailed;
        }

        var logins = await users.GetLoginsAsync(user);
        var login = logins.SingleOrDefault(l => l.LoginProvider == request.Provider);
        if (login == null)
        {
            return ApiErrorCode.ExternalLoginFailed;
        }

        await db.AcquireLockAsync(ExternalLogin.IdentityLock(request.Provider, login.ProviderKey), ct);
        await db.AcquireLockAsync(ExternalLogin.ProviderLock(request.UserId, request.Provider), ct);
        if (!await users.HasPasswordAsync(user) &&
            !logins.Any(l => l.LoginProvider != request.Provider && Enabled(l.LoginProvider)))
        {
            return ApiErrorCode.LastSignInMethod;
        }

        if (await db.DeleteLoginAsync(user.Id, request.Provider, login.ProviderKey, ct) != 1 ||
            !(await users.UpdateSecurityStampAsync(user)).Succeeded)
        {
            return ApiErrorCode.ExternalLoginFailed;
        }

        if (request.Provider == "Telegram")
        {
            await db.TelegramPreferences.Where(p => p.UserId == request.UserId).ExecuteDeleteAsync(ct);
        }

        await transaction.CommitAsync(ct);
        await signIn.SignOutAsync();
        return null;
    }

    private bool Enabled(string provider) => provider switch
    {
        "Telegram" => !string.IsNullOrWhiteSpace(configuration["Telegram:BotToken"]) ||
            !string.IsNullOrWhiteSpace(configuration["Authentication:Telegram:ClientId"]),
        "Google" or "Yandex" => !string.IsNullOrWhiteSpace(configuration[$"Authentication:{provider}:ClientId"]),
        _ => false
    };
}
