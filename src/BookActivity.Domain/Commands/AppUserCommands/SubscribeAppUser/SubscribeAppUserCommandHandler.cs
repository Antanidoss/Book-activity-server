using BookActivity.Domain.Events.AppUserEvents;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Commands.AppUserCommands.SubscribeAppUser;

internal sealed class SubscribeAppUserCommandHandler(IDbContext db) : IRequestHandler<SubscribeAppUserCommand, ValidationResult>
{
    public async Task<ValidationResult> Handle(SubscribeAppUserCommand request, CancellationToken cancellationToken)
    {
        if (request.UserIdWhoSubscribed == Guid.Empty || request.SubscribedUserId == Guid.Empty ||
            request.UserIdWhoSubscribed == request.SubscribedUserId)
            return new(new[] { new ValidationFailure("", "Choose another user to follow.") });

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.AcquireLockAsync($"follow:{request.UserIdWhoSubscribed}:{request.SubscribedUserId}", cancellationToken);
        if (await db.Subscriptions.AnyAsync(s => s.UserIdWhoSubscribed == request.UserIdWhoSubscribed &&
            s.SubscribedUserId == request.SubscribedUserId, cancellationToken))
            return new();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == request.UserIdWhoSubscribed, cancellationToken);
        if (user == null || !await db.Users.AnyAsync(u => u.Id == request.SubscribedUserId, cancellationToken))
            return new(new[] { new ValidationFailure("", "User not found.") });

        var subscription = new Subscription(request.UserIdWhoSubscribed, request.SubscribedUserId);
        subscription.AddDomainEvent(new SubscribeAppUserEvent(request.SubscribedUserId, request.UserIdWhoSubscribed, user.UserName));
        db.Subscriptions.Add(subscription);
        await db.SaveCommandChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new();
    }
}
