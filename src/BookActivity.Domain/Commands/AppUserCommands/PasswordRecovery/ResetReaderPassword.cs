using System;

namespace BookActivity.Domain.Commands.AppUserCommands.PasswordRecovery;

public sealed class ResetReaderPassword(Guid userId, string token, string password) : Command
{
    public Guid UserId { get; } = userId;

    public string Token { get; } = token;

    public string Password { get; } = password;
}
