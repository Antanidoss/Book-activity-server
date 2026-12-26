using BookActivity.Api.Controllers;
using BookActivity.Common.Test;
using BookActivity.Domain.Commands.ActiveBookCommands.RemoveActiveBook;
using BookActivity.Domain.Commands.AppUserCommands;
using BookActivity.Domain.Commands.ReaderFiles;
using BookActivity.Domain.Commands.ReaderPosition;
using BookActivity.Domain.Commands.Shelves;
using BookActivity.Domain.Diary;
using BookActivity.Domain.Models;
using BookActivity.Shared.Models;
using HotChocolate;
using HotChocolate.Execution;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;

namespace BookActivity.Domain.Test;

public class LibraryCacheTests : BaseTest
{
    private const int PageSize = 40;

    private static async Task<JsonElement> Page(IServiceProvider services, Guid? shelfId = null, int skip = 0,
        bool withFullRead = true, bool? completed = null, string title = null, string sort = "CREATED_DESC")
    {
        var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
        var request = OperationRequestBuilder.New().SetDocument("""
            query ($skip: Int!, $take: Int!, $withFullRead: Boolean!, $completed: Boolean,
                   $shelfId: UUID, $title: String, $sort: LibraryPageSort!) {
              activeBooks: libraryPage(skip: $skip, take: $take, sort: $sort, shelfId: $shelfId,
                                       withFullRead: $withFullRead, completed: $completed, title: $title) {
                totalCount
                items {
                  id hasFile readingFraction paperPageCount timeOfUpdate
                  book { id title coverUrl openLibraryCoverId averageRating hasOpinion isWanted }
                }
              }
            }
            """).SetVariableValues(new Dictionary<string, object>
        {
            ["skip"] = skip,
            ["take"] = PageSize,
            ["sort"] = sort,
            ["shelfId"] = shelfId?.ToString(),
            ["withFullRead"] = withFullRead,
            ["completed"] = completed,
            ["title"] = title
        }).Build();
        var result = await executor.ExecuteAsync(request);
        using var json = JsonDocument.Parse(result.ToJson());
        Assert.That(json.RootElement.TryGetProperty("errors", out _), Is.False, result.ToJson());
        return json.RootElement.GetProperty("data").GetProperty("activeBooks").Clone();
    }

    [Test]
    public Task LibraryPageUsesOneFileLookupForAllBooksAndKeepsPositionLive() =>
        WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id)
            {
                TimeOfCreation = DateTime.UtcNow.AddDays(-1)
            };
            db.ActiveBooks.Add(active);
            for (var i = 1; i < PageSize; i++)
            {
                var other = new Book($"Book {i}", "Description", [], []);
                db.Books.Add(other);
                db.ActiveBooks.Add(new ActiveBook(other.Id, _currentUser.Id));
            }

            var file = new ReaderFile
            {
                ActiveBookId = active.Id,
                FileName = "read.pdf",
                Content = [1],
                PageCount = 42,
                Version = Guid.NewGuid(),
                PositionVersion = Guid.NewGuid()
            };
            db.ReaderFiles.Add(file);
            await db.SaveChangesAsync();

            var database = db.Database.GetDbConnection().Database;
            using (var sql = new SqlCapture(database))
            {
                var page = await Page(services);
                var items = page.GetProperty("items").EnumerateArray().ToArray();
                Assert.That(items, Has.Length.EqualTo(PageSize));
                foreach (var item in items)
                {
                    Assert.That(item.GetProperty("hasFile").GetBoolean(),
                        Is.EqualTo(item.GetProperty("id").GetGuid() == active.Id));
                }

                Assert.That(sql.Commands.Count(s => s.Contains("reader_files")), Is.EqualTo(1));
                Assert.That(string.Join('\n', sql.Commands), Does.Not.Contain("Content")
                    .And.Not.Contain("Position").And.Not.Contain("ImageData"));
            }

            var ascending = await Page(services, sort: "CREATED_ASC");
            var descending = await Page(services);
            Assert.That(ascending.GetProperty("items")[0].GetProperty("id").GetGuid(),
                Is.EqualTo(descending.GetProperty("items")[PageSize - 1].GetProperty("id").GetGuid()));

            var sender = services.GetRequiredService<ISender>();
            var diary = new GetDiary(_currentUser.Id);
            Assert.That((await sender.Send(diary)).Entries.Single(e => e.ActiveBookId == active.Id).PageCount,
                Is.EqualTo(42));
            using (var sql = new SqlCapture(database))
            {
                await Page(services);
                await WithServicesAsync(async (scope, _) =>
                {
                    var next = scope.GetRequiredService<ISender>();
                    await next.Send(diary);
                    Assert.That(sql.Commands, Is.Empty);
                    var position = new GetReaderPosition(active.Id, _currentUser.Id);
                    await next.Send(position);
                    await next.Send(position);
                    Assert.That(sql.Commands, Has.Count.EqualTo(2));
                });
            }

            var deleted = await sender.Send(new DeleteReaderFile(active.Id, _currentUser.Id, file.Version));
            Assert.That(deleted.Status, Is.EqualTo(ReaderFileStatus.Ok));
            var refreshed = await Page(services);
            Assert.That(refreshed.GetProperty("items").EnumerateArray().Any(i => i.GetProperty("hasFile").GetBoolean()),
                Is.False);
            Assert.That((await sender.Send(diary)).Entries.Single(e => e.ActiveBookId == active.Id).PageCount, Is.Null);
        });

    [Test]
    public Task RepeatingCompletedBookWithoutShelvesClearsWantedFlag() =>
        WithServicesAsync(async (services, db) =>
        {
            var sender = services.GetRequiredService<ISender>();
            var user = _currentUser.Id;
            var book = await DbDataCreator.CreateBookAsync(db);
            var completed = new CreateCompletedBook(book.Id, user);
            await sender.Send(completed);
            await sender.Send(new SetWantedBook(user, book.Id, true));
            var before = (await Page(services)).GetProperty("items")[0].GetProperty("book");
            Assert.That(before.GetProperty("isWanted").GetBoolean(), Is.True);

            db.ClearChangeTracker();
            Assert.That((await sender.Send(completed)).Status, Is.EqualTo(ReaderFileStatus.Ok));
            var after = (await Page(services)).GetProperty("items")[0].GetProperty("book");
            Assert.That(after.GetProperty("isWanted").GetBoolean(), Is.False);
        });

    [Test]
    public Task LibraryFollowsUploadReplacementProgressAndRemoval() =>
        WithServicesAsync(async (services, db) =>
        {
            var sender = services.GetRequiredService<ISender>();
            var user = _currentUser.Id;
            var files = new ReaderFileController(sender, _currentUser);
            var positions = new ReaderPositionController(sender, _currentUser);
            var diary = new GetDiary(user);
            var book = await DbDataCreator.CreateBookAsync(db);
            Assert.That((await Page(services)).GetProperty("totalCount").GetInt32(), Is.Zero);
            Assert.That((await sender.Send(diary)).Entries, Is.Empty);

            var active = new ActiveBook(book.Id, user);
            db.ActiveBooks.Add(active);
            await db.SaveChangesAsync();
            Assert.That((await Page(services)).GetProperty("items")[0].GetProperty("hasFile").GetBoolean(), Is.False);
            Assert.That((await sender.Send(diary)).Entries.Single().PageCount, Is.Null);

            foreach (var pages in new[] { 10, 20 })
            {
                db.ClearChangeTracker();
                var result = await files.Upload(active.Id, ReaderPageCountTests.Pdf(pages), default);
                Assert.That(result, Is.InstanceOf<OkObjectResult>());
                var uploaded = (await Page(services)).GetProperty("items")[0];
                Assert.That(uploaded.GetProperty("hasFile").GetBoolean(), Is.True);
                Assert.That((await sender.Send(diary)).Entries.Single().PageCount, Is.EqualTo(pages));
            }

            await Page(services, sort: "UPDATED_DESC");
            db.ClearChangeTracker();
            var file = await db.ReaderFiles.AsNoTracking().SingleAsync();
            var update = new PositionUpdate(file.Version, file.PositionVersion, "page:10", .5, 10);
            Assert.That(await positions.Put(active.Id, update, default), Is.InstanceOf<OkObjectResult>());
            var item = (await Page(services, sort: "UPDATED_DESC")).GetProperty("items")[0];
            Assert.That(item.GetProperty("readingFraction").GetDouble(), Is.EqualTo(.5));
            Assert.That((await sender.Send(diary)).Pages, Is.EqualTo(10));

            db.ClearChangeTracker();
            await sender.Send(new RemoveActiveBookCommand(active.Id, user));
            Assert.That((await Page(services)).GetProperty("totalCount").GetInt32(), Is.Zero);
            Assert.That((await sender.Send(diary)).Entries, Is.Empty);
        });

    [Test]
    public Task PageFiltersAndDiaryRefreshOnProgressAndReread() =>
        WithServicesAsync(async (services, db) =>
        {
            var sender = services.GetRequiredService<ISender>();
            var user = _currentUser.Id;
            var book = await DbDataCreator.CreateBookAsync(db, "Test title");
            var active = new ActiveBook(book.Id, user) { PaperPageCount = 100 };
            db.ActiveBooks.Add(active);
            await db.SaveChangesAsync();

            Assert.That((await Page(services, withFullRead: false)).GetProperty("totalCount").GetInt32(),
                Is.EqualTo(1));
            Assert.That((await Page(services, completed: true)).GetProperty("totalCount").GetInt32(), Is.Zero);
            Assert.That((await Page(services, title: "MISSING")).GetProperty("totalCount").GetInt32(), Is.Zero);
            Assert.That((await Page(services, title: "TITLE")).GetProperty("totalCount").GetInt32(), Is.EqualTo(1));
            Assert.That((await Page(services, skip: 1)).GetProperty("items").GetArrayLength(), Is.Zero);
            Assert.That((await Page(services, skip: -1)).GetProperty("totalCount").GetInt32(), Is.Zero);
            Assert.That((await Page(services, title: "\0")).GetProperty("totalCount").GetInt32(), Is.Zero);
            var diary = new GetDiary(user);
            await sender.Send(diary);
            var finish = new UpdatePaperPage(active.Id, user, 100, null);
            await using (var transaction = await db.Database.BeginTransactionAsync())
            {
                Assert.That((await sender.Send(finish)).Status, Is.EqualTo(ReaderFileStatus.Ok));
                await transaction.RollbackAsync();
            }

            db.ClearChangeTracker();
            using (var sql = new SqlCapture(db.Database.GetDbConnection().Database))
            {
                Assert.That((await Page(services, completed: true)).GetProperty("totalCount").GetInt32(), Is.Zero);
                await WithServicesAsync(async (scope, _) =>
                {
                    Assert.That((await scope.GetRequiredService<ISender>().Send(diary)).Pages, Is.Zero);
                });
                Assert.That(sql.Commands, Is.Empty);
            }

            await sender.Send(finish);
            Assert.That((await Page(services, withFullRead: false)).GetProperty("totalCount").GetInt32(), Is.Zero);
            Assert.That((await Page(services, completed: true)).GetProperty("totalCount").GetInt32(), Is.EqualTo(1));
            Assert.That((await sender.Send(diary)).Pages, Is.EqualTo(100));
            Assert.That(await sender.Send(new Reread(user, active.Id, 1)), Is.True);
            Assert.That((await Page(services, withFullRead: false)).GetProperty("totalCount").GetInt32(),
                Is.EqualTo(1));
            Assert.That((await sender.Send(diary)).Entries.Single().Number, Is.EqualTo(2));
        });

    [Test]
    public Task PrivatePagesAndShelvesStayWithTheirOwnerAndRefreshAfterMembershipChanges() =>
        WithServicesAsync(async (services, db) =>
        {
            var sender = services.GetRequiredService<ISender>();
            var owner = _currentUser.Id;
            var book = await DbDataCreator.CreateBookAsync(db);
            var create = new CreateShelf(owner, "Private", null);
            await sender.Send(create);
            var layout = new GetShelfLayout(owner);
            var list = new ListShelves(owner, book.Id);
            var books = new ListShelfBooks(owner, create.Id, 0);
            await Page(services, create.Id);
            await sender.Send(layout);
            await sender.Send(list);
            await sender.Send(books);
            using (var sql = new SqlCapture(db.Database.GetDbConnection().Database))
            {
                await WithServicesAsync(async (scope, _) =>
                {
                    var next = scope.GetRequiredService<ISender>();
                    await next.Send(layout);
                    await next.Send(list);
                    await next.Send(books);
                });
                Assert.That(sql.Commands, Is.Empty);
            }

            await sender.Send(new SetShelfBook(owner, create.Id, book.Id, true));
            Assert.That((await sender.Send(list)).Single().ContainsBook, Is.True);
            Assert.That((await sender.Send(layout)).Shelves.Single().Count, Is.EqualTo(1));
            Assert.That(await sender.Send(books), Has.Length.EqualTo(1));
            Assert.That((await Page(services, create.Id)).GetProperty("items")[0].GetProperty("hasFile")
                .GetBoolean(), Is.False);
            await Page(services);
            var other = new AppUser("other", "other@example.com");
            db.Users.Add(other);
            await db.SaveChangesAsync();
            _currentUser = new CurrentUser { Id = other.Id };
            Assert.That(await sender.Send(new ListShelfBooks(other.Id, create.Id, 0)), Is.Null);
            Assert.That((await Page(services, create.Id)).GetProperty("totalCount").GetInt32(), Is.Zero);
            Assert.That((await Page(services)).GetProperty("totalCount").GetInt32(), Is.Zero);
            Assert.That((await sender.Send(new GetShelfLayout(other.Id))).Shelves, Is.Empty);

            _currentUser = null;
            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            var guest = await executor.ExecuteAsync(
                "{ libraryPage(skip: 0 take: 40 sort: CREATED_DESC) { totalCount } }");
            Assert.That(guest.ToJson(), Does.Contain("UNAUTHENTICATED"));
        });
}
