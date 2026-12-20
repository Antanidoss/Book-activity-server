using System;
using MediatR;

namespace BookActivity.Domain.Commands.AppUserCommands;

public sealed record SetWantedBook(Guid UserId, Guid BookId, bool Wanted) : IRequest<bool>;
