using System;
using MediatR;

namespace BookActivity.Domain.Commands.AppUserCommands.PasswordRecovery;

public sealed record IssuePasswordResetLink(string Email) : IRequest<(Guid UserId, string Email, string Token)?>;
