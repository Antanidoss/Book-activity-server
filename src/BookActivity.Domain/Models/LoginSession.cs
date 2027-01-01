using BookActivity.Shared.Constants;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using System;
using System.Globalization;

namespace BookActivity.Domain.Models;

public static class LoginSession
{
    public static readonly object ReaderActivity = new();
    private const string TelegramWeb = "book-activity:telegram-web";
    private const string TelegramStart = "book-activity:telegram-start";
    private static readonly TimeSpan TelegramIdle = TimeSpan.FromHours(24);

    internal static AuthenticationProperties Properties(bool rememberMe) => new()
    {
        IsPersistent = rememberMe,
        ExpiresUtc = DateTimeOffset.UtcNow.Add(rememberMe ? TimeSpan.FromDays(7) : TimeSpan.FromMinutes(30)),
        AllowRefresh = false
    };

    internal static AuthenticationProperties TelegramBrowser(bool rememberMe)
    {
        var properties = Properties(rememberMe);
        properties.SetString(TelegramWeb, bool.TrueString);
        return properties;
    }

    internal static AuthenticationProperties Telegram(DateTimeOffset signedInAt, DateTimeOffset now)
    {
        var properties = new AuthenticationProperties
        {
            IssuedUtc = now,
            ExpiresUtc = now.Add(TelegramIdle),
            AllowRefresh = false
        };
        properties.SetString(TelegramStart, signedInAt.ToString("O", CultureInfo.InvariantCulture));
        return properties;
    }

    // Cookie renewal changes IssuedUtc, but must never count as a recent sign-in.
    public static DateTimeOffset? SignedInAt(AuthenticationProperties properties) =>
        properties?.GetString(TelegramStart) is string start
            ? DateTimeOffset.ParseExact(start, "O", CultureInfo.InvariantCulture)
            : properties?.IssuedUtc;

    public static bool IsTelegram(AuthenticationProperties properties) =>
        properties?.Items.ContainsKey(TelegramStart) == true;

    public static void ValidateTelegram(CookieValidatePrincipalContext context)
    {
        var properties = context.Properties;
        var miniApp = IsTelegram(properties);
        if ((miniApp || properties.Items.ContainsKey(TelegramWeb)) &&
            context.Principal.IsInRole(RoleNamesConstants.Admin))
        {
            context.RejectPrincipal();
            return;
        }

        if (!miniApp)
        {
            return;
        }

        var now = context.Options.TimeProvider.GetUtcNow();
        var limit = SignedInAt(properties).Value.AddDays(7);
        if (now >= limit || now >= properties.ExpiresUtc)
        {
            context.RejectPrincipal();
            return;
        }

        if (!context.HttpContext.Items.ContainsKey(ReaderActivity))
        {
            return;
        }

        var expires = now.Add(TelegramIdle);
        if (expires > limit)
        {
            expires = limit;
        }

        if (expires.ToUnixTimeSeconds() > properties.ExpiresUtc.Value.ToUnixTimeSeconds())
        {
            properties.IssuedUtc = now;
            properties.ExpiresUtc = expires;
            context.ShouldRenew = true;
        }
    }
}
