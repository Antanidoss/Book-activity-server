using System;

namespace BookActivity.Domain.Commands.AppUserCommands.EmailVerification;

public sealed class ConfirmEmailChange(Guid userId, string email, string code) : Command
{
    public Guid UserId { get; } = userId;

    public string Email { get; } = email?.Trim();

    public string Code { get; } = code;
}
