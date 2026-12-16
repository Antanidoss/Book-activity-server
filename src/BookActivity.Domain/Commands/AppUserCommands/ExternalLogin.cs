using BookActivity.Shared.Models;
using MediatR;
using System;

namespace BookActivity.Domain.Commands.AppUserCommands;

public sealed record ExternalLogin(string Provider, string Key, string Email, Guid? LinkUserId,
    bool RememberMe, bool RejectAdmin = false, string VerificationCode = null) : IRequest<ApiErrorCode?>;
