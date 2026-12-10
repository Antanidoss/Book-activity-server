using Microsoft.AspNetCore.Authentication;
using System;

namespace BookActivity.Domain.Models;

internal static class LoginSession
{
    public static AuthenticationProperties Properties(bool rememberMe) => new()
    {
        IsPersistent = rememberMe,
        ExpiresUtc = DateTimeOffset.UtcNow.Add(rememberMe ? TimeSpan.FromDays(7) : TimeSpan.FromMinutes(30)),
        AllowRefresh = false
    };
}
