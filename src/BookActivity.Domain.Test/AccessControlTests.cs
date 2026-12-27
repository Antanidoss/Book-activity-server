using BookActivity.Common.Test;
using BookActivity.Domain.Commands.BookNoteCommands.AddBookNote;
using BookActivity.Domain.Commands.UserNotificationCommands.RemoveUserNotifications;
using BookActivity.Domain.Models;
using BookActivity.Domain.Queries.UserNotifications;
using BookActivity.Api.Controllers;
using BookActivity.Domain.Interfaces;
using FluentValidation.Results;
using HotChocolate;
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
            var owner = new UserNotificationController(mediator, _currentUser);
            var ownerResult = await owner.GetUserNotificationsAsync();
            var otherResult = await mediator.SendQueryAsync(new GetUserNotificationsQuery(Guid.NewGuid()));

            Assert.That(ownerResult.Value.Select(n => n.Description), Is.EqualTo(new[] { "private" }));
            Assert.That(otherResult, Is.Empty);
            Assert.CatchAsync<OperationCanceledException>(() =>
                owner.GetUserNotificationsAsync(ct: new CancellationToken(canceled: true)));
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task OnlyOwnerCanAddNote(bool owner)
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 0.0 / 100 };
            db.ActiveBooks.Add(active);
            await db.SaveChangesAsync();
            if (!owner)
                _currentUser.Id = Guid.NewGuid();
            var handler = services.GetRequiredService<IRequestHandler<AddBookNoteCommand, ValidationResult>>();
            var result = await handler.Handle(new(active.Id, "note"), default);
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

    [TestCase("guest")]
    [TestCase("other")]
    [TestCase("owner")]
    public async Task GraphqlDoesNotExposeNestedNotesOrNoteFilters(string viewer)
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 0.0 / 100 };
            db.ActiveBooks.Add(active);
            db.BookNotes.Add(new BookNote("private note", active.Id));
            db.BookNotes.Add(new BookNote("public quote", active.Id) { IsQuote = true });
            await db.SaveChangesAsync();
            var ownerId = _currentUser.Id;
            if (viewer == "guest")
                _currentUser = null;
            if (viewer == "other")
                _currentUser.Id = Guid.NewGuid();

            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            var schema = executor.Schema.ToString();
            foreach (var type in new[] { "ActiveBook", "ActiveBookFilterInput", "ActiveBookSortInput" })
            {
                var definition = System.Text.RegularExpressions.Regex.Match(schema, $@"(?:type|input) {type}\s*\{{[^}}]*\}}").Value;
                Assert.That(definition, Is.Not.Empty, type);
                Assert.That(definition, Does.Not.Contain("bookNotes"), type);
            }

            var queries = new[]
            {
                $"{{ bookById(bookId: \"{book.Id}\") {{ activeBooks {{ bookNotes {{ note }} }} }} }}",
                $"{{ activeBooks(userId: \"{ownerId}\", take: 10) {{ items {{ bookNotes {{ note }} }} }} }}",
                $"{{ activeBooks(userId: \"{ownerId}\", where: {{ bookNotes: {{ some: {{ note: {{ eq: \"private note\" }} }} }} }}) {{ totalCount }} }}",
                $"{{ bookNotes(userId: \"{ownerId}\", where: {{ activeBook: {{ bookNotes: {{ some: {{ note: {{ eq: \"private note\" }} }} }} }} }}) {{ totalCount }} }}"
            };
            foreach (var query in queries)
            {
                var response = (await executor.ExecuteAsync(query)).ToJson();
                Assert.That(response, Does.Contain("errors"), query);
                Assert.That(response, Does.Not.Contain("private note\"}"), query);
            }

            var notes = (await executor.ExecuteAsync($"{{ bookNotes(userId: \"{ownerId}\") {{ items {{ note }} }} }}")).ToJson();
            Assert.That(notes, Does.Contain("public quote"));
            Assert.That(notes.Contains("private note"), Is.EqualTo(viewer == "owner"));
        });
    }
}
