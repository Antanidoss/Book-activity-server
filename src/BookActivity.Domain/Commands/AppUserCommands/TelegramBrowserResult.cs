using BookActivity.Shared.Models;

namespace BookActivity.Domain.Commands.AppUserCommands;

public sealed record TelegramBrowserResult(ApiErrorCode? Error = null, string Nonce = null,
    string UserName = null, string Telegram = null, string Start = null);
