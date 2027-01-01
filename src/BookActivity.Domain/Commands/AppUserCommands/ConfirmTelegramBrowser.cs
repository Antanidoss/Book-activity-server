using MediatR;

namespace BookActivity.Domain.Commands.AppUserCommands;

public sealed record ConfirmTelegramBrowser(string Nonce, bool Confirm) : IRequest<TelegramBrowserResult>;
