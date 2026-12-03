using BookActivity.Domain.Interfaces;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Commands.AppUserCommands.UnsubscribeAppUser;

internal sealed class UnsubscribeAppUserCommandHandler(IDbContext db) : IRequestHandler<UnsubscribeAppUserCommand, ValidationResult>
{
    public async Task<ValidationResult> Handle(UnsubscribeAppUserCommand request, CancellationToken cancellationToken)
    {
        if (request.UserIdWhoUnsubscribed == Guid.Empty || request.UnsubscribedUserId == Guid.Empty)
            return new(new[] { new ValidationFailure("", "User IDs are required.") });
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.AcquireLockAsync($"follow:{request.UserIdWhoUnsubscribed}:{request.UnsubscribedUserId}", cancellationToken);
        var subscription = await db.Subscriptions.FirstOrDefaultAsync(s =>
            s.UserIdWhoSubscribed == request.UserIdWhoUnsubscribed && s.SubscribedUserId == request.UnsubscribedUserId, cancellationToken);
        if (subscription != null)
        {
            db.Subscriptions.Remove(subscription);
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new();
    }
}
