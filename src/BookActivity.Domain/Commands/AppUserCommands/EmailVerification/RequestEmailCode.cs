using System;

namespace BookActivity.Domain.Commands.AppUserCommands.EmailVerification;

public sealed class RequestEmailCode(string email, Guid? userId = null, string password = null,
    DateTimeOffset? signedInAt = null, string yandexKey = null) : Command
{
    public string Email { get; } = email?.Trim();

    public Guid? UserId { get; } = userId;

    public string Password { get; } = password;

    public DateTimeOffset? SignedInAt { get; } = signedInAt;

    public string YandexKey { get; } = yandexKey;
}
