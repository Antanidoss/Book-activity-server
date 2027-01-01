using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Commands.AppUserCommands;

public sealed record TelegramLogin(string InitData, Guid? LinkUserId = null, DateTimeOffset? SignedInAt = null)
    : IRequest<TelegramLoginResult>;
public sealed record TelegramLoginResult(bool Linked, ApiErrorCode? Error = null);
public sealed record GetTelegramSettings(Guid UserId) : IRequest<TelegramSettings>;
public sealed record TelegramSettings(bool Linked, bool Notifications, bool Reminders, bool Weekly);
public sealed record SaveTelegramSettings(Guid UserId, bool Notifications, bool Reminders, bool Weekly)
    : IRequest<ApiErrorCode?>;
public sealed record UnlinkTelegram(Guid UserId) : IRequest<ApiErrorCode?>;

internal sealed class TelegramAccountHandler(IDbContext db, UserManager<AppUser> users, SignInManager<AppUser> signIn,
    ISender sender, IConfiguration configuration, TimeProvider clock) :
    IRequestHandler<TelegramLogin, TelegramLoginResult>,
    IRequestHandler<GetTelegramSettings, TelegramSettings>,
    IRequestHandler<SaveTelegramSettings, ApiErrorCode?>,
    IRequestHandler<UnlinkTelegram, ApiErrorCode?>
{
    private const string Provider = "Telegram";

    public async Task<TelegramLoginResult> Handle(TelegramLogin request, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var key = TelegramLaunch.Verify(request.InitData, configuration["Telegram:BotToken"], now);
        if (key == null)
        {
            return new(false, ApiErrorCode.ExternalLoginFailed);
        }

        if (request.LinkUserId.HasValue)
        {
            if (!request.SignedInAt.HasValue || request.SignedInAt < now.AddMinutes(-5))
            {
                return new(false, ApiErrorCode.RecentLoginRequired);
            }
        }
        else if (!await db.UserLogins.AnyAsync(l => l.LoginProvider == Provider && l.ProviderKey == key, ct))
        {
            // The same WebView can be reused after switching Telegram accounts.
            await signIn.SignOutAsync();
            return new(false);
        }

        var error = await sender.Send(new ExternalLogin(Provider, key, null, request.LinkUserId,
            RememberMe: false, RejectAdmin: true), ct);
        return new(error == null, error);
    }

    public async Task<TelegramSettings> Handle(GetTelegramSettings request, CancellationToken ct)
    {
        var prefs = await db.TelegramPreferences.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == request.UserId, ct);
        return new(await Logins(request.UserId).AnyAsync(ct), prefs?.Notifications == true,
            prefs?.Reminders == true, prefs?.Weekly == true);
    }

    public async Task<ApiErrorCode?> Handle(SaveTelegramSettings request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.AcquireLockAsync($"external-user:{request.UserId}:{Provider}", ct);
        if (!await Logins(request.UserId).AnyAsync(ct))
        {
            return ApiErrorCode.ExternalLoginFailed;
        }

        var prefs = await db.TelegramPreferences.SingleOrDefaultAsync(p => p.UserId == request.UserId, ct);
        if (prefs == null)
        {
            prefs = new TelegramPreferences { UserId = request.UserId, NotificationsSinceUtc = clock.GetUtcNow().UtcDateTime };
            db.TelegramPreferences.Add(prefs);
        }

        if (request.Notifications && !prefs.Notifications)
        {
            prefs.NotificationsSinceUtc = clock.GetUtcNow().UtcDateTime;
            prefs.LastNotificationUtc = null;
        }

        prefs.Notifications = request.Notifications;
        prefs.Weekly = request.Weekly;
        prefs.Reminders = request.Reminders;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return null;
    }

    public async Task<ApiErrorCode?> Handle(UnlinkTelegram request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.AcquireLockAsync($"external-user:{request.UserId}:{Provider}", ct);
        var user = await users.FindByIdAsync(request.UserId.ToString());
        var key = await Logins(request.UserId).SingleOrDefaultAsync(ct);
        if (user == null || key == null || (!await users.HasPasswordAsync(user) &&
            !(await users.GetLoginsAsync(user)).Any(l => l.LoginProvider != Provider)))
        {
            return ApiErrorCode.ExternalLoginFailed;
        }

        if (await db.DeleteTelegramLoginAsync(user.Id, key, ct) != 1 ||
            !(await users.UpdateSecurityStampAsync(user)).Succeeded)
        {
            return ApiErrorCode.ExternalLoginFailed;
        }

        await db.TelegramPreferences.Where(p => p.UserId == request.UserId).ExecuteDeleteAsync(ct);
        await transaction.CommitAsync(ct);
        await signIn.SignOutAsync();
        return null;
    }

    private IQueryable<string> Logins(Guid userId) => db.UserLogins
        .Where(l => l.LoginProvider == Provider && l.UserId == userId).Select(l => l.ProviderKey);
}
