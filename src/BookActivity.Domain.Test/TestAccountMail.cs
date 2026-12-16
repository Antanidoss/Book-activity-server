using System.Collections.Concurrent;
using BookActivity.Domain.Commands.AppUserCommands.EmailVerification;

namespace BookActivity.Domain.Test;

internal sealed class TestAccountMail : IAccountMail
{
    public ConcurrentDictionary<string, string> Codes { get; } = new();

    public Task<bool> SendCodeAsync(string email, string code, bool change, CancellationToken ct)
    {
        Codes[email] = code;
        return Task.FromResult(true);
    }

    public Task NotifyChangedAsync(string previousEmail, CancellationToken ct) => Task.CompletedTask;
}
