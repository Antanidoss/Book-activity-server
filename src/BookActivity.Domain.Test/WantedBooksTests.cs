using BookActivity.Common.Test;
using BookActivity.Domain.Commands.AppUserCommands;
using HotChocolate;
using HotChocolate.Execution;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public class WantedBooksTests : BaseTest
{
    [Test]
    public async Task SavesAndRemovesWantedBookWithoutDuplicates()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db, title: "Wanted", authorIds: Array.Empty<Guid>(), categoryIds: Array.Empty<Guid>());
            var sender = services.GetRequiredService<ISender>();
            Assert.That(await sender.Send(new SetWantedBook(_currentUser.Id, Guid.NewGuid(), true)), Is.False);
            Assert.That(await sender.Send(new SetWantedBook(_currentUser.Id, book.Id, true)), Is.True);
            Assert.That(await sender.Send(new SetWantedBook(_currentUser.Id, book.Id, true)), Is.True);
            db.ClearChangeTracker();
            var user = await db.Users.Include(u => u.WantedBooks).SingleAsync(u => u.Id == _currentUser.Id);
            Assert.That(user.WantedBooks.Select(b => b.Id), Is.EquivalentTo(new[] { book.Id }));
            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            var response = await executor.ExecuteAsync($"{{ wantedBooks(userId: \"{_currentUser.Id}\", skip: 0, take: 3) {{ totalCount items {{ id title }} }} }}");
            Assert.That(response.ToJson(), Does.Contain("Wanted"));
            var bookResponse = await executor.ExecuteAsync($"{{ bookById(bookId: \"{book.Id}\") {{ isWanted }} }}");
            using var json = System.Text.Json.JsonDocument.Parse(bookResponse.ToJson());
            Assert.That(json.RootElement.GetProperty("data").GetProperty("bookById")[0].GetProperty("isWanted").GetBoolean(), Is.True);
            Assert.That(await sender.Send(new SetWantedBook(_currentUser.Id, book.Id, false)), Is.True);
            Assert.That(await sender.Send(new SetWantedBook(_currentUser.Id, book.Id, false)), Is.True);
            db.ClearChangeTracker();
            user = await db.Users.Include(u => u.WantedBooks).SingleAsync(u => u.Id == _currentUser.Id);
            Assert.That(user.WantedBooks, Is.Empty);
        });
    }
}
