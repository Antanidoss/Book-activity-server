using BookActivity.Shared.Models;
using MediatR;
using System;

namespace BookActivity.Domain.Commands.AppUserCommands;

public sealed record UnlinkLogin(Guid UserId, string Provider) : IRequest<ApiErrorCode?>;
