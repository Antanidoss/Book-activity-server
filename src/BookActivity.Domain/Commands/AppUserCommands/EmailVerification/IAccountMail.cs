using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Commands.AppUserCommands.EmailVerification;

public interface IAccountMail
{
    Task<bool> SendCodeAsync(string email, string code, bool change, CancellationToken ct);

    Task NotifyChangedAsync(string previousEmail, CancellationToken ct);
}
