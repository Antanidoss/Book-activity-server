using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.AspNetCore.Identity;

namespace BookActivity.Domain.Commands.AppUserCommands.Logout;

internal sealed class LogoutCommandHandler(UserManager<AppUser> users, SignInManager<AppUser> signIn)
    : IRequestHandler<LogoutCommand, LogoutStatus>
{
    public async Task<LogoutStatus> Handle(LogoutCommand request, CancellationToken cancellationToken)
    {
        var user = await users.GetUserAsync(request.Principal);
        if (user == null)
            return LogoutStatus.UserNotFound;

        var result = await users.UpdateSecurityStampAsync(user);
        if (!result.Succeeded)
            return LogoutStatus.Failed;

        await signIn.SignOutAsync();
        return LogoutStatus.Success;
    }
}
