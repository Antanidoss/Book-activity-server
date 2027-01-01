using MediatR;

namespace BookActivity.Domain.Commands.AppUserCommands;

public sealed record TelegramBrowserLogin(string Provider, string Key, string Request)
    : IRequest<TelegramBrowserResult>
{
    public const string Purpose = "BookActivity.TelegramLink.v1";
}
