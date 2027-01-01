using AutoMapper;
using BookActivity.Application.Models.Dto.Create;
using BookActivity.Common.Test;
using BookActivity.Domain.Commands.BookNoteCommands.AddBookNote;
using BookActivity.Domain.Commands.BookNoteCommands;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Infrastructure.Data.Graphql.Queries;
using Microsoft.EntityFrameworkCore;
using HotChocolate.Execution;
using HotChocolate;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public class QuoteTests : BaseTest
{
    [TestCase(true)]
    [TestCase(false)]
    public async Task RejectsInvalidNoteTextWithoutWriting(bool isQuote)
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 0.0 / 100 };
            db.ActiveBooks.Add(active);
            await db.SaveChangesAsync();
            foreach (var text in new[] { null, "", "   ", "a\0b", new string('x', 3001) })
            {
                using var scope = services.CreateScope();
                var result = await scope.ServiceProvider.GetRequiredService<IMediatorHandler>().SendCommandAsync(new AddBookNoteCommand(active.Id, text) { IsQuote = isQuote });
                Assert.That(result.IsValid, Is.False);
                Assert.That(result.Errors.Single().ErrorCode, Is.EqualTo("4002"));
            }

            Assert.That(await db.BookNotes.CountAsync(), Is.Zero);
            using var validScope = services.CreateScope();
            var valid = await validScope.ServiceProvider.GetRequiredService<IMediatorHandler>().SendCommandAsync(new AddBookNoteCommand(active.Id, new string('x', 3000)) { IsQuote = isQuote });
            Assert.That(valid.IsValid, Is.True);
            Assert.That(await db.BookNotes.CountAsync(), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task QuoteLocationIsSavedOnlyForTheOwnersCurrentFileAndHiddenFromOthers()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 0.0 / 100 };
            var version = Guid.NewGuid();
            db.ActiveBooks.Add(active);
            db.ReaderFiles.Add(new ReaderFile { ActiveBookId = active.Id, ActiveBook = active, Version = version, PositionVersion = Guid.NewGuid(), FileName = "book.pdf", Content = new byte[] { 1 } });
            await db.SaveChangesAsync();
            var dto = new CreateBookNoteDto { ActiveBookId = active.Id, Note = "text", IsQuote = true, QuoteFileVersion = version, QuoteLocation = "pdf:2:0:4" };
            var mediator = services.GetRequiredService<IMediatorHandler>();
            var mapper = services.GetRequiredService<IMapper>();
            Assert.That((await mediator.SendCommandAsync(mapper.Map<AddBookNoteCommand>(dto))).IsValid, Is.True);
            Assert.That((await db.BookNotes.SingleAsync()).QuoteLocation, Is.EqualTo(dto.QuoteLocation));
            dto.QuoteFileVersion = Guid.NewGuid();
            Assert.That((await mediator.SendCommandAsync(mapper.Map<AddBookNoteCommand>(dto))).IsValid, Is.False);
            var query = new QuoteQuery();
            Assert.That(await query.GetQuoteLocations((BookActivityContext)db, _currentUser, active.Id).CountAsync(), Is.EqualTo(1));
            Assert.That(await query.GetQuoteLocations((BookActivityContext)db, new BookActivity.Shared.Models.CurrentUser { Id = Guid.NewGuid() }, active.Id).CountAsync(), Is.Zero);
            var other = await query.GetQuotes((BookActivityContext)db, new BookActivity.Shared.Models.CurrentUser { Id = Guid.NewGuid() }, book.Id, null).SingleAsync();
            Assert.That(other.QuoteLocation, Is.Null);
            Assert.That(other.ActiveBookId, Is.Null);
            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            var response = await executor.ExecuteAsync($"{{ quoteLocations(activeBookId: \"{active.Id}\") {{ id quoteLocation quoteFileVersion }} quotes(bookId: \"{book.Id}\") {{ items {{ activeBookId quoteLocation quoteFileVersion }} }} }}");
            Assert.That(response.ToJson(), Does.Contain("pdf:2:0:4").And.Not.Contain("errors"));
            var hidden = await executor.ExecuteAsync("{ __type(name: \"BookNote\") { fields { name } } }");
            Assert.That(hidden.ToJson(), Does.Not.Contain("quoteLocation").And.Not.Contain("quoteFileVersion"));
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task CreatingNotePersistsItsQuoteFlag(bool isQuote)
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 0.0 / 100 };
            db.ActiveBooks.Add(active);
            await db.SaveChangesAsync();
            var dto = new CreateBookNoteDto { ActiveBookId = active.Id, Note = "text", IsQuote = isQuote };
            var command = services.GetRequiredService<IMapper>().Map<AddBookNoteCommand>(dto);
            var result = await services.GetRequiredService<IMediatorHandler>().SendCommandAsync(command);
            Assert.That(result.IsValid, Is.True);
            Assert.That((await db.BookNotes.SingleAsync()).IsQuote, Is.EqualTo(isQuote));
        });
    }

    [Test]
    public async Task GraphqlExposesPaginatedQuotes()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db, imageData: new byte[] { 3 });
            book.OpenLibraryCoverId = 123;
            var active = new ActiveBook(book.Id, _currentUser.Id);
            db.ActiveBooks.Add(active);
            db.BookNotes.Add(new BookNote("visible quote", active.Id) { IsQuote = true });
            db.BookNotes.Add(new BookNote("hidden note", active.Id));
            await db.SaveChangesAsync();
            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            var response = await executor.ExecuteAsync($"{{ quotes(bookId: \"{book.Id}\", take: 10, skip: 0) {{ totalCount items {{ note likesCount hasLike userName bookImageDataBase64 bookOpenLibraryCoverId }} }} }}");
            var json = response.ToJson();
            Assert.That(json, Does.Contain("visible quote").And.Contain("Aw==").And.Contain("123").And.Not.Contain("hidden note").And.Not.Contain("errors"));
        });
    }

    [Test]
    public async Task GuestsCanLoadQuotes()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 0.0 / 100 };
            db.ActiveBooks.Add(active);
            db.BookNotes.Add(new BookNote("quote", active.Id) { IsQuote = true });
            await db.SaveChangesAsync();
            _currentUser = null;
            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            var response = await executor.ExecuteAsync($"{{ quotes(bookId: \"{book.Id}\", take: 10, skip: 0) {{ totalCount items {{ id note bookId bookTitle userId userName likesCount hasLike }} }} }}");
            var json = response.ToJson();
            Assert.That(json, Does.Contain("quote").And.Not.Contain("errors"));
        });
    }

    [Test]
    public async Task QuotesAreRankedByLikesAndNotesCannotBeLiked()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var activeBook = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 0.0 / 100 };
            db.ActiveBooks.Add(activeBook);
            var first = new BookNote("popular", activeBook.Id) { IsQuote = true };
            var second = new BookNote("other", activeBook.Id) { IsQuote = true };
            var note = new BookNote("private", activeBook.Id);
            db.BookNotes.AddRange(first, second, note);
            await db.SaveChangesAsync();
            var mediator = services.GetRequiredService<IMediatorHandler>();
            Assert.That((await mediator.SendCommandAsync(new ChangeQuoteLike(note.Id, _currentUser.Id, true))).IsValid, Is.False);
            Assert.That((await mediator.SendCommandAsync(new ChangeQuoteLike(first.Id, _currentUser.Id, true))).IsValid, Is.True);
            Assert.That((await mediator.SendCommandAsync(new ChangeQuoteLike(first.Id, _currentUser.Id, true))).IsValid, Is.True);
            var result = await new QuoteQuery().GetQuotes((BookActivityContext)db, _currentUser, book.Id, null).ToListAsync();
            Assert.That(result.Select(q => q.Note), Is.EqualTo(new[] { "popular", "other" }));
            Assert.That(result[0].LikesCount, Is.EqualTo(1));
            Assert.That(result[0].HasLike, Is.True);
            Assert.That((await mediator.SendCommandAsync(new ChangeQuoteLike(first.Id, _currentUser.Id, false))).IsValid, Is.True);
            Assert.That((await mediator.SendCommandAsync(new ChangeQuoteLike(first.Id, _currentUser.Id, false))).IsValid, Is.True);
            Assert.That(await db.BookNoteLikes.CountAsync(), Is.Zero);
        });
    }
    [Test]
    public async Task OnlyOwnerCanDeleteQuotesIncludingTheirReactions()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 0.0 / 100 };
            var quote = new BookNote("quote", active.Id) { IsQuote = true };
            var note = new BookNote("note", active.Id);
            db.ActiveBooks.Add(active);
            db.BookNotes.AddRange(quote, note);
            await db.SaveChangesAsync();
            var mediator = services.GetRequiredService<IMediatorHandler>();
            Assert.That((await mediator.SendCommandAsync(new ChangeQuoteLike(quote.Id, _currentUser.Id, true))).IsValid, Is.True);
            Assert.That((await mediator.SendCommandAsync(new DeleteQuote(quote.Id, Guid.NewGuid()))).IsValid, Is.False);
            Assert.That((await mediator.SendCommandAsync(new DeleteQuote(note.Id, _currentUser.Id))).IsValid, Is.False);
            Assert.That((await mediator.SendCommandAsync(new DeleteQuote(quote.Id, _currentUser.Id))).IsValid, Is.True);
            Assert.That(await db.BookNotes.AnyAsync(n => n.Id == quote.Id), Is.False);
            Assert.That(await db.BookNoteLikes.AnyAsync(), Is.False);
            Assert.That(await db.BookNotes.AnyAsync(n => n.Id == note.Id), Is.True);
        });
    }
}

