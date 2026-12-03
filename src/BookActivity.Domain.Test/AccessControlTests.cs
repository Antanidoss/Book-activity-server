using BookActivity.Common.Test;
using BookActivity.Domain.Commands.BookNoteCommands.AddBookNote;
using BookActivity.Domain.Commands.UserNotificationCommands.RemoveUserNotifications;
using BookActivity.Domain.Models;
using BookActivity.Domain.Queries.UserNotifications;
using BookActivity.Api.Controllers;
using BookActivity.Domain.Interfaces;
using AutoMapper;
using FluentValidation.Results;
using HotChocolate.Execution;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public class AccessControlTests : BaseTest
{
    [Test]
    public async Task NotificationListOnlyIncludesTheRecipient()
    {
        await WithServicesAsync(async (services, db) =>
        {
            db.Notifications.Add(new Notification("private", _currentUser.Id));
            await db.SaveChangesAsync();

            var mediator = services.GetRequiredService<IMediatorHandler>();
            var owner = new UserNotificationController(mediator, services.GetRequiredService<IMapper>(), _currentUser);
            var ownerResult = await owner.GetUserNotificationsAsync();
            var otherResult = await mediator.SendQueryAsync(new GetUserNotificationsQuery(Guid.NewGuid()));

            Assert.That(ownerResult.Select(n => n.Description), Is.EqualTo(new[] { "private" }));
            Assert.That(otherResult, Is.Empty);
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task OnlyOwnerCanAddNote(bool owner)
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(100, 0, book.Id, _currentUser.Id);
            db.ActiveBooks.Add(active);
            await db.SaveChangesAsync();
            if (!owner)
                _currentUser.Id = Guid.NewGuid();
            var handler = services.GetRequiredService<IRequestHandler<AddBookNoteCommand, ValidationResult>>();
            var result = await handler.Handle(new(active.Id, "note", "white", "black"), default);
            Assert.That(result.IsValid, Is.EqualTo(owner));
            Assert.That(await db.BookNotes.CountAsync(), Is.EqualTo(owner ? 1 : 0));
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task OnlyRecipientCanDeleteNotification(bool owner)
    {
        await WithServicesAsync(async (services, db) =>
        {
            var notification = new Notification("private", _currentUser.Id);
            db.Notifications.Add(notification);
            await db.SaveChangesAsync();
            db.ClearChangeTracker();
            if (!owner)
                _currentUser.Id = Guid.NewGuid();
            var handler = services.GetRequiredService<IRequestHandler<RemoveUserNotificationsCommand, ValidationResult>>();
            var result = await handler.Handle(new(notification.Id), default);
            Assert.That(result.IsValid, Is.EqualTo(owner));
            Assert.That(await db.Notifications.AnyAsync(), Is.EqualTo(!owner));
        });
    }

    [Test]
    public async Task GraphqlDoesNotExposeIdentitySecretsOrPrivateNavigations()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            var schema = executor.Schema.ToString();
            foreach (var field in new[] { "passwordHash", "securityStamp", "concurrencyStamp", "normalizedEmail", "phoneNumber" })
                Assert.That(schema, Does.Not.Contain(field), field);
            var user = System.Text.RegularExpressions.Regex.Match(schema, @"type AppUser\s*\{[^}]*\}").Value;
            Assert.That(user, Does.Not.Contain("notifications"));
            Assert.That(user, Does.Not.Contain("email"));
        });
    }
}
