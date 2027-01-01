using BookActivity.Shared.Models;
using MediatR;
using System;

namespace BookActivity.Domain.Commands.AppUserCommands;

public sealed record ExternalLogin(string Provider, string Key, string Email, Guid? LinkUserId,
    bool RememberMe, bool RejectAdmin = false, string VerificationCode = null,
    string ExpectedStamp = null, bool CreateTelegramAccount = false,
    bool MiniApp = false, DateTimeOffset? SignedInAt = null) : IRequest<ApiErrorCode?>
{
    internal static string IdentityLock(string provider, string key) => $"external:{provider}:{key}";

    internal static string ProviderLock(Guid id, string provider) => $"external-user:{id}:{provider}";
}
