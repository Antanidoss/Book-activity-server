using System.Security.Claims;
using MediatR;

namespace BookActivity.Domain.Commands.AppUserCommands.Logout;

public enum LogoutStatus
{
    Success, UserNotFound, Failed
}
