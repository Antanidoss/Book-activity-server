using BookActivity.Common.Test;
using BookActivity.Domain.Commands.ActiveBookCommands.RemoveActiveBook;
using BookActivity.Domain.Commands.AppUserCommands;
using BookActivity.Domain.Commands.Shelves;
using BookActivity.Domain.Models;
using HotChocolate;
using System.Text.Json;
using HotChocolate.Execution;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public class WantedBooksTests : BaseTest
{
    [Test]
    public async Task SuggestionsFilterBeforePagingAndKeepPrivatePlansHidden()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var userId = _currentUser.Id;
            var sender = services.GetRequiredService<ISender>();
            var author = await DbDataCreator.CreateAuthorAsync(db, "Jack", "London");
            foreach (var title in new[] { "Sea Wolf", "Sea Tales", "White Fang" })
            {
                var book = await DbDataCreator.CreateBookAsync(db, title, authorIds: [author.Id], categoryIds: []);
                await sender.Send(new CreateShelf(userId, title, book.Id));
            }

            db.ClearChangeTracker();
            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            var result = await executor.ExecuteAsync($$$"""
                query ($filter: WantedBookFilterInput = { title: { contains: "sEA" } },
                       $title: String! = "sEA", $order: [LibraryBookSortInput!] = [{timeOfUpdate: DESC}, {book: {id: ASC}}, {id: ASC}]) {
                  wantedBooks(userId: "{{{userId}}}", take: 1, where: $filter) {
                    totalCount items { title bookAuthors { author { surname } } }
                  }
                  libraryBooks(take: 1, where: { book: { title: { contains: $title } } }, order: $order) {
                    totalCount items { id readingFraction book { title bookAuthors { author { surname } } } }
                  }
                }
                """);
            var json = JsonSerializer.Deserialize<JsonElement>(result.ToJson());
            Assert.That(json.TryGetProperty("errors", out _), Is.False, result.ToJson());
            foreach (var field in new[] { "wantedBooks", "libraryBooks" })
            {
                var list = json.GetProperty("data").GetProperty(field);
                Assert.That(list.GetProperty("totalCount").GetInt32(), Is.EqualTo(2));
                Assert.That(list.GetProperty("items").GetArrayLength(), Is.EqualTo(1));
                Assert.That(list.GetProperty("items").ToString(), Does.Contain("London"));
            }

            _currentUser.Id = Guid.NewGuid();
            var other = await executor.ExecuteAsync($$$"""
                { wantedBooks(userId: "{{{userId}}}", where: {title: {contains: "sea"}}) { totalCount } }
                """);
            Assert.That(JsonSerializer.Deserialize<JsonElement>(other.ToJson()).GetProperty("data")
                .GetProperty("wantedBooks").GetProperty("totalCount").GetInt32(), Is.Zero);
        });
    }

    [Test]
    public async Task LibraryRetainsBothReadingsAndReturnsTheLastRemovedBookToPrivatePlans()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var userId = _currentUser.Id;
            var book = await DbDataCreator.CreateBookAsync(db);
            var reading = new ActiveBook(book.Id, userId) { ReadingFraction = 0.5 };
            var finished = new ActiveBook(book.Id, userId) { ReadingFraction = 1 };
            db.ActiveBooks.AddRange(reading, finished);
            await db.SaveChangesAsync();
            var sender = services.GetRequiredService<ISender>();
            await sender.Send(new CreateShelf(userId, "Summer", book.Id));
            db.ClearChangeTracker();
            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            var result = await executor.ExecuteAsync("{ libraryBooks { totalCount items { id } } }");
            var data = JsonSerializer.Deserialize<JsonElement>(result.ToJson());
            Assert.That(data.GetProperty("data").GetProperty("libraryBooks").GetProperty("totalCount").GetInt32(),
                Is.EqualTo(2));

            await sender.Send(new RemoveActiveBookCommand(reading.Id, userId));
            Assert.That(await db.LibraryPlans.AnyAsync(), Is.False);
            await sender.Send(new RemoveActiveBookCommand(finished.Id, userId));
            Assert.That(await db.LibraryPlans.AnyAsync(p => p.UserId == userId && p.BookId == book.Id), Is.True);
            Assert.That(await db.Users.SelectMany(u => u.WantedBooks).AnyAsync(), Is.False);

            await sender.Send(new SetWantedBook(userId, book.Id, false));
            Assert.That(await db.LibraryPlans.AnyAsync(), Is.False);
            Assert.That(await db.BookShelfItems.AnyAsync(i => i.BookId == book.Id), Is.True);
            var after = await executor.ExecuteAsync("{ libraryBooks { items { book { isWanted } } } }");
            var library = JsonSerializer.Deserialize<JsonElement>(after.ToJson()).GetProperty("data").GetProperty("libraryBooks");
            Assert.That(library.GetProperty("items")[0].GetProperty("book").GetProperty("isWanted").GetBoolean(), Is.False);
        });
    }

    [Test]
    [Category("FreshDatabase")]
    public async Task LibraryMigrationKeepsLargeCollectionsPrivateAndSkipsStartedBooks()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var userId = _currentUser.Id;
            var unread = await DbDataCreator.CreateBookAsync(db, title: "Private", authorIds: [], categoryIds: []);
            var started = await DbDataCreator.CreateBookAsync(db, title: "Started", authorIds: [], categoryIds: []);
            var bookmark = await DbDataCreator.CreateBookAsync(db, title: "Public", authorIds: [], categoryIds: []);
            var user = await db.Users.SingleAsync(u => u.Id == userId);
            user.WantedBooks.Add(await db.Books.SingleAsync(b => b.Id == bookmark.Id));
            db.ActiveBooks.Add(new ActiveBook(started.Id, userId));
            for (var i = 0; i < 11; i++)
            {
                var shelf = new BookShelf { UserId = userId, Name = $"Old {i}", CreatedAt = DateTime.UtcNow };
                shelf.Items.Add(new BookShelfItem { BookId = unread.Id });
                shelf.Items.Add(new BookShelfItem { BookId = started.Id });
                db.BookShelves.Add(shelf);
            }

            await db.SaveChangesAsync();
            db.ClearChangeTracker();
            await db.Database.MigrateAsync("20261217180318_ReadingDiary");
            await db.Database.MigrateAsync();
            Assert.That(await db.LibraryPlans.Select(p => p.BookId).ToArrayAsync(),
                Is.EquivalentTo(new[] { unread.Id, bookmark.Id }));
            Assert.That(await db.BookShelves.CountAsync(), Is.EqualTo(11));
            Assert.That(await db.BookShelves.AnyAsync(s => s.IsPublic), Is.False);
            Assert.That(await db.BookShelfItems.CountAsync(), Is.EqualTo(22));

            _currentUser.Id = Guid.NewGuid();
            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            var profile = await executor.ExecuteAsync(
                $"{{ profileShelves(userId: \"{userId}\") {{ order shelves {{ name }} }} }}");
            Assert.That(profile.ToJson(), Does.Not.Contain("errors").And.Not.Contain("Old "));
            var result = await executor.ExecuteAsync($"{{ wantedBooks(userId: \"{userId}\") {{ items {{ title }} }} }}");
            Assert.That(result.ToJson(), Does.Contain("Public").And.Not.Contain("Private"));
        });
    }

    [Test]
    public async Task PrivatePlansAppearOnceInTheLibraryAndOnlyInTheOwnersWantedBooks()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var sender = services.GetRequiredService<ISender>();
            var userId = _currentUser.Id;
            var book = await DbDataCreator.CreateBookAsync(db, title: "Planned");
            var other = await DbDataCreator.CreateBookAsync(db, title: "Started", authorIds: [], categoryIds: []);
            var first = new CreateShelf(userId, "Test", book.Id);
            await sender.Send(first);
            await sender.Send(new CreateShelf(userId, "Second", book.Id));
            db.ActiveBooks.Add(new ActiveBook(other.Id, userId) { ReadingFraction = 0.2 });
            await db.SaveChangesAsync();
            db.ClearChangeTracker();
            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();

            async Task<JsonElement> Library(string args = "")
            {
                var result = await executor.ExecuteAsync($$$"""
                    query ($order: [LibraryBookSortInput!] = [{timeOfCreation: DESC}, {book: {id: ASC}}]) {
                      libraryBooks(take: 40, order: $order {{{args}}}) {
                        totalCount items { id readingFraction timeOfUpdate paperPageCount book {
                            id title coverUrl openLibraryCoverId averageRating hasOpinion } }
                    } }
                    """);
                var data = JsonSerializer.Deserialize<JsonElement>(result.ToJson());
                Assert.That(data.TryGetProperty("errors", out _), Is.False, result.ToJson());
                return data.GetProperty("data").GetProperty("libraryBooks");
            }

            Assert.That((await Library()).GetProperty("totalCount").GetInt32(), Is.EqualTo(2));
            var shelf = await Library($", shelfId: \"{first.Id}\"");
            var reading = await Library(", withFullRead: false");
            Assert.That(reading.GetProperty("totalCount").GetInt32(), Is.EqualTo(1));
            Assert.That((await Library(", completed: true")).GetProperty("totalCount").GetInt32(), Is.Zero);
            Assert.That(shelf.GetProperty("items").GetArrayLength(), Is.EqualTo(1));
            Assert.That(shelf.GetProperty("items")[0].GetProperty("id").ValueKind, Is.EqualTo(JsonValueKind.Null));
            var filtered = await Library(", where: {book: {title: {contains: \"Start\"}}}");
            Assert.That(filtered.GetProperty("items")[0].GetProperty("readingFraction").GetDouble(), Is.EqualTo(0.2));
            Assert.That((await Library($", shelfId: \"{Guid.NewGuid()}\"")).GetProperty("totalCount").GetInt32(), Is.Zero);
            var wanted = await executor.ExecuteAsync($"{{ wantedBooks(userId: \"{userId}\") {{ items {{ title }} }} }}");
            Assert.That(wanted.ToJson(), Does.Contain("Planned"));
            Assert.That(await db.Users.Where(u => u.Id == userId).SelectMany(u => u.WantedBooks).AnyAsync(), Is.False);
            await sender.Send(new DeleteShelf(userId, first.Id));
            Assert.That((await Library()).GetProperty("totalCount").GetInt32(), Is.EqualTo(2));
        });
    }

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
