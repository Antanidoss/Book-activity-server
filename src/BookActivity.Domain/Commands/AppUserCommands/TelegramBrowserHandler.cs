using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using System;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Commands.AppUserCommands;

internal sealed class TelegramBrowserHandler(UserManager<AppUser> users, SignInManager<AppUser> signIn,
    IDataProtectionProvider protection, TimeProvider clock, ISender sender, IDbContext db) :
    IRequestHandler<TelegramBrowserLogin, TelegramBrowserResult>,
    IRequestHandler<ConfirmTelegramBrowser, TelegramBrowserResult>
{
    private const string Nonce = "telegramNonce";
    private const string Launch = "telegramLaunch";
    private const string Stamp = "stamp";
    private static readonly TelegramBrowserResult Failed = new(ApiErrorCode.ExternalLoginFailed);

    public async Task<TelegramBrowserResult> Handle(TelegramBrowserLogin request, CancellationToken ct)
    {
        TelegramLaunch launch;
        try
        {
            var json = protection.CreateProtector(TelegramBrowserLogin.Purpose).ToTimeLimitedDataProtector()
                .Unprotect(request.Request);
            launch = JsonSerializer.Deserialize<TelegramLaunch>(json);
        }
        catch (CryptographicException)
        {
            return Failed;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.AcquireLockAsync(ExternalLogin.IdentityLock(request.Provider, request.Key), ct);
        var user = await users.FindByLoginAsync(request.Provider, request.Key);
        if (user == null)
        {
            return new(ApiErrorCode.ExternalAccountNeedsLink);
        }

        if (user.IsDemo || await users.IsInRoleAsync(user, "Admin") || !await signIn.CanSignInAsync(user) ||
            await users.IsLockedOutAsync(user) || await users.GetTwoFactorEnabledAsync(user))
        {
            return Failed;
        }

        await transaction.CommitAsync(ct);

        // Keep the browser's application session separate, even when it belongs to another reader.
        var nonce = Guid.NewGuid().ToString("N");
        var expires = clock.GetUtcNow().AddMinutes(5);
        var pending = new AuthenticationProperties
        {
            AllowRefresh = false,
            ExpiresUtc = launch.Expires < expires ? launch.Expires : expires
        };
        pending.Items[Nonce] = nonce;
        pending.Items[Launch] = JsonSerializer.Serialize(launch);
        pending.Items[Stamp] = user.SecurityStamp;
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user.Id.ToString())],
            IdentityConstants.ExternalScheme);
        await signIn.Context.SignInAsync(IdentityConstants.ExternalScheme, new ClaimsPrincipal(identity), pending);
        return new(Nonce: nonce);
    }

    public async Task<TelegramBrowserResult> Handle(ConfirmTelegramBrowser request, CancellationToken ct)
    {
        var pending = await signIn.Context.AuthenticateAsync(IdentityConstants.ExternalScheme);
        if (!pending.Succeeded || string.IsNullOrEmpty(request.Nonce) ||
            !pending.Properties.Items.TryGetValue(Nonce, out var nonce) || nonce != request.Nonce)
        {
            return Failed;
        }

        var launch = JsonSerializer.Deserialize<TelegramLaunch>(pending.Properties.Items[Launch]);
        var user = await users.FindByIdAsync(pending.Principal.FindFirstValue(ClaimTypes.NameIdentifier));
        if (user == null || pending.Properties.Items[Stamp] != user.SecurityStamp || launch.Expires <= clock.GetUtcNow())
        {
            return Failed;
        }

        if (!request.Confirm)
        {
            return new(UserName: user.UserName, Telegram: launch.Label, Start: launch.Start);
        }

        var error = await sender.Send(new ExternalLogin("Telegram", launch.Key, null, user.Id, false,
            RejectAdmin: true, ExpectedStamp: user.SecurityStamp), ct);
        await signIn.Context.SignOutAsync(IdentityConstants.ExternalScheme);
        return new(error);
    }
}
