using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.DataProtection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Commands.AppUserCommands;

public sealed record TelegramLogin(string InitData, Guid? LinkUserId = null, DateTimeOffset? SignedInAt = null,
    Guid? ExpectedUserId = null, bool CreateAccount = false)
    : IRequest<TelegramLoginResult>;
public sealed record TelegramLoginResult(bool Linked, ApiErrorCode? Error = null,
    string Telegram = null, string BrowserRequest = null);
public sealed record GetTelegramSettings(Guid UserId) : IRequest<TelegramSettings>;
public sealed record TelegramSettings(bool Linked, bool Notifications, bool Reminders, bool Weekly, string TelegramId);
public sealed record SaveTelegramSettings(Guid UserId, bool Notifications, bool Reminders, bool Weekly)
    : IRequest<ApiErrorCode?>;

internal sealed class TelegramAccountHandler(IDbContext db, SignInManager<AppUser> signIn,
    ISender sender, IConfiguration configuration, TimeProvider clock, IDataProtectionProvider protection) :
    IRequestHandler<TelegramLogin, TelegramLoginResult>,
    IRequestHandler<GetTelegramSettings, TelegramSettings>,
    IRequestHandler<SaveTelegramSettings, ApiErrorCode?>
{
    internal const string Provider = "Telegram";

    public async Task<TelegramLoginResult> Handle(TelegramLogin request, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var launch = TelegramLaunch.Verify(request.InitData, configuration["Telegram:BotToken"], now);
        if (launch == null)
        {
            return new(false, ApiErrorCode.ExternalLoginFailed);
        }

        var key = launch.Key;
        if (request.LinkUserId.HasValue)
        {
            if (request.ExpectedUserId.HasValue && request.ExpectedUserId != request.LinkUserId)
            {
                return new(false, ApiErrorCode.ExternalLoginFailed);
            }

            if (!request.SignedInAt.HasValue || request.SignedInAt < now.AddMinutes(-5))
            {
                return new(false, ApiErrorCode.RecentLoginRequired);
            }
        }
        else if (!request.CreateAccount &&
            !await db.UserLogins.AnyAsync(l => l.LoginProvider == Provider && l.ProviderKey == key, ct))
        {
            // The same WebView can be reused after switching Telegram accounts.
            await signIn.SignOutAsync();
            var ticket = protection.CreateProtector(TelegramBrowserLogin.Purpose).ToTimeLimitedDataProtector()
                .Protect(JsonSerializer.Serialize(launch), launch.Expires);
            return new(false, Telegram: launch.Label, BrowserRequest: ticket);
        }

        var error = await sender.Send(new ExternalLogin(Provider, key, null, request.LinkUserId,
            RememberMe: false, RejectAdmin: true, CreateTelegramAccount: request.CreateAccount), ct);
        if (error == null && request.LinkUserId.HasValue)
        {
            await signIn.Context.SignInAsync(IdentityConstants.ApplicationScheme, signIn.Context.User,
                LoginSession.Telegram(request.SignedInAt.Value, now));
        }

        return new(error == null, error);
    }

    public async Task<TelegramSettings> Handle(GetTelegramSettings request, CancellationToken ct)
    {
        var prefs = await db.TelegramPreferences.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == request.UserId, ct);
        var key = await Logins(request.UserId).SingleOrDefaultAsync(ct);
        return new(key != null, prefs?.Notifications == true, prefs?.Reminders == true, prefs?.Weekly == true, key);
    }

    public async Task<ApiErrorCode?> Handle(SaveTelegramSettings request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.AcquireLockAsync(ExternalLogin.ProviderLock(request.UserId, Provider), ct);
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

    private IQueryable<string> Logins(Guid userId) => db.UserLogins
        .Where(l => l.LoginProvider == Provider && l.UserId == userId).Select(l => l.ProviderKey);
}
